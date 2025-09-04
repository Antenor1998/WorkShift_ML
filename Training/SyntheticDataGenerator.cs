using WorkShiftML.Domain;
using WorkShiftML.Enums;
using WorkShiftML.Features;
using WorkShiftML.Infrastructure;

namespace WorkShiftML.Training
{
    public class SyntheticDataGenerator
    {
        private readonly Random _random;
        private readonly IWorkingHoursRepository _repo;

        public SyntheticDataGenerator(IWorkingHoursRepository repo, int seed = 42)
        {
            _random = new Random(seed);
            _repo = repo;
        }

        public async Task<List<AttendanceEventRow>> GenerateAsync(
            int employeeCount = 50,
            int daysPerEmployee = 30,
            string? outputCsvPath = null)
        {
            var events = new List<AttendanceEventRow>();

            // Obtener todos los dynamic schedules únicos
            var allDetails = await GetAllDetailsAsync();
            var scheduleIds = allDetails.Select(d => d.DynamicScheduleId).Distinct().ToList();

            Console.WriteLine($"📊 Generando datos para {employeeCount} empleados x {daysPerEmployee} días");
            Console.WriteLine($"🏢 Usando {scheduleIds.Count} horarios diferentes");

            for (int empId = 1; empId <= employeeCount; empId++)
            {
                var employeeEvents = await GenerateEmployeeEventsAsync(empId.ToString(), daysPerEmployee, scheduleIds);
                events.AddRange(employeeEvents);

                if (empId % 10 == 0)
                    Console.WriteLine($"✅ Generados {empId}/{employeeCount} empleados");
            }

            Console.WriteLine($"🎯 Total eventos generados: {events.Count}");

            // Agregar secuencias nocturnas específicas
            var nightSequences = GenerateNightShiftSequences();
            events.AddRange(nightSequences);
            
            Console.WriteLine($"🌙 Total eventos con secuencias nocturnas: {events.Count}");

            // Guardar CSV si se especifica
            if (!string.IsNullOrEmpty(outputCsvPath))
            {
                await SaveToCsvAsync(events, outputCsvPath);
                Console.WriteLine($"💾 Datos guardados en: {outputCsvPath}");
            }

            return events;
        }

        private async Task<List<WorkingHourDetail>> GetAllDetailsAsync() {
            // Como no tenemos método para obtener todos, simulamos con IDs conocidos
            var allDetails = new List<WorkingHourDetail>();

            // Basándome en tu CSV, veo que hay dynamicScheduleId = 8
            // Probamos algunos IDs comunes
            for (int scheduleId = 1; scheduleId <= 20; scheduleId++) {
                var details = await _repo.GetDetailsByDynamicScheduleAsync(scheduleId);
                allDetails.AddRange(details);
            }

            return allDetails.DistinctBy(d => d.WorkingHourDetailId).ToList();
        }

        private async Task<List<AttendanceEventRow>> GenerateEmployeeEventsAsync(
            string employeeId, 
            int days, 
            List<int> scheduleIds)
        {
            var events = new List<AttendanceEventRow>();
            var baseDate = DateTime.Today.AddDays(-days);

            // Asignar un horario aleatorio al empleado
            var scheduleId = scheduleIds[_random.Next(scheduleIds.Count)];
            var schedule = await _repo.GetDetailsByDynamicScheduleAsync(scheduleId);
            
            if (!schedule.Any()) return events;

            PrevEventContext? prevContext = null;

            for (int day = 0; day < days; day++)
            {
                var currentDate = baseDate.AddDays(day);
                var dayOfWeek = (int)currentDate.DayOfWeek; // 0=Sunday, 1=Monday...
                
                // Mapear a CSV format (0=Sunday, 1=Monday...)
                var csvDayOfWeek = dayOfWeek;
                
                // NUEVO: Obtener TODOS los eventos para este día de la semana
                var daySchedules = schedule.Where(s => s.DayOfWeekCsv == csvDayOfWeek && !s.IsRestDay).ToList();
                if (!daySchedules.Any()) continue;

                // Simular probabilidad de asistencia (95%)
                if (_random.NextDouble() < 0.05) continue; // 5% ausentismo

                // MEJORADO: Generar eventos para cada tipo de horario del día
                var dayEventsList = new List<AttendanceEventRow>();
                
                foreach (var daySchedule in daySchedules.OrderBy(s => s.Type))
                {
                    var dayEvents = GenerateDayEvents(employeeId, currentDate, daySchedule, prevContext);
                    dayEventsList.AddRange(dayEvents);

                    // Actualizar contexto con el último evento generado
                    if (dayEvents.Any())
                    {
                        var lastEvent = dayEvents.Last();
                        prevContext = new PrevEventContext
                        {
                            TimestampLocal = lastEvent.TimestampLocal,
                            EventType = Enum.Parse<EventType>(lastEvent.Label)
                        };
                    }
                }

                // Ordenar eventos del día por timestamp para mantener secuencia lógica
                dayEventsList = dayEventsList.OrderBy(e => e.TimestampLocal).ToList();
                events.AddRange(dayEventsList);
            }

            return events;
        }

        private List<AttendanceEventRow> GenerateDayEvents(
            string employeeId,
            DateTime date,
            WorkingHourDetail schedule,
            PrevEventContext? prevContext)
        {
            var events = new List<AttendanceEventRow>();

            // Generar eventos para el horario según su tipo
            var checkInTime = FeatureBuilder.Combine(date, schedule.CheckInTimeOnly);
            var checkOutTime = FeatureBuilder.Combine(date, schedule.CheckOutTimeOnly);
            
            // Para turnos nocturnos, el checkout puede ser al día siguiente
            if (schedule.CheckOutHour < schedule.CheckInHour)
            {
                checkOutTime = checkOutTime.AddDays(1);
            }

            // Determinar tipos de evento basado en el Type del horario
            EventType checkInEventType, checkOutEventType;
            
            if (schedule.Type == 0) // Horario de Trabajo
            {
                checkInEventType = EventType.CheckIn;
                checkOutEventType = EventType.CheckOut;
            }
            else if (schedule.Type == 1) // Horario de Comida
            {
                checkInEventType = EventType.LunchOut;  // Salida a comer
                checkOutEventType = EventType.LunchIn;   // Regreso de comer
            }
            else
            {
                // Fallback para tipos no reconocidos
                checkInEventType = EventType.CheckIn;
                checkOutEventType = EventType.CheckOut;
            }

            // Generar evento de inicio (CheckIn/LunchOut)
            var checkInVariation = schedule.Type == 1 ? 10 : 15; // Menos variación para comida
            var actualCheckInTime = AddVariation(checkInTime, checkInVariation);
            var checkInEvent = CreateEvent(employeeId, actualCheckInTime, schedule, checkInEventType, prevContext);
            events.Add(checkInEvent);

            // Actualizar contexto para el próximo evento
            var updatedContext = new PrevEventContext
            {
                TimestampLocal = actualCheckInTime,
                EventType = checkInEventType
            };

            // Generar evento de fin (CheckOut/LunchIn)
            var checkOutVariation = schedule.Type == 1 ? 10 : 25; // Menos variación para comida
            var actualCheckOutTime = AddVariation(checkOutTime, checkOutVariation);
            var checkOutEvent = CreateEvent(employeeId, actualCheckOutTime, schedule, checkOutEventType, updatedContext);
            events.Add(checkOutEvent);

            return events;
        }

        private DateTime AddVariation(DateTime baseTime, int maxMinutes)
        {
            var variation = _random.Next(-maxMinutes, maxMinutes + 1);
            return baseTime.AddMinutes(variation);
        }

        private AttendanceEventRow CreateEvent(
            string employeeId,
            DateTime timestamp,
            WorkingHourDetail schedule,
            EventType eventType,
            PrevEventContext? prevContext)
        {
            var features = FeatureBuilder.BuildFeaturesForDetail(
                employeeId, timestamp, schedule, prevContext);

            features.Label = eventType.ToString();
            return features;
        }

        private async Task SaveToCsvAsync(List<AttendanceEventRow> events, string csvPath)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(csvPath)!);

            var lines = new List<string>();
            
            // Header
            lines.Add("EmployeeId,WorkingHourDetailId,WorkingHourId,DynamicScheduleId,TimestampLocal," +
                     "Dow,Hour,HourSin,HourCos,IsWeekend,InsideWorkWindow,DeltaStartMin,DeltaEndMin," +
                     "NearLunchInMin,NearLunchOutMin,MinutesSincePrev,Prev_CheckIn,Prev_CheckOut," +
                     "Prev_LunchIn,Prev_LunchOut,Label");

            // Data
            foreach (var e in events)
            {
                lines.Add($"{e.EmployeeId},{e.WorkingHourDetailId},{e.WorkingHourId},{e.DynamicScheduleId}," +
                         $"{e.TimestampLocal:yyyy-MM-dd HH:mm:ss},{e.Dow},{e.Hour:F2},{e.HourSin:F4},{e.HourCos:F4}," +
                         $"{e.IsWeekend},{e.InsideWorkWindow},{e.DeltaStartMin:F1},{e.DeltaEndMin:F1}," +
                         $"{e.NearLunchInMin:F1},{e.NearLunchOutMin:F1},{e.MinutesSincePrev:F1}," +
                         $"{e.Prev_CheckIn},{e.Prev_CheckOut},{e.Prev_LunchIn},{e.Prev_LunchOut},{e.Label}");
            }

            await File.WriteAllLinesAsync(csvPath, lines);
        }

        private List<AttendanceEventRow> GenerateNightShiftSequences()
        {
            var sequences = new List<AttendanceEventRow>();
            
            // Casos específicos para turnos 22:00-05:00 (como el schedule ID 8)
            var nightCheckInSchedule = new WorkingHourDetail
            {
                DynamicScheduleId = 8,
                CheckInHour = 22m,
                CheckOutHour = 5m,
                WorkingHourDetailId = 3369,
                DayOfWeekCsv = 1, // Lunes como ejemplo
                Type = 0 // CheckIn
            };

            var nightCheckOutSchedule = new WorkingHourDetail
            {
                DynamicScheduleId = 8,
                CheckInHour = 22m,
                CheckOutHour = 5m,
                WorkingHourDetailId = 3369,
                DayOfWeekCsv = 1, // Lunes como ejemplo
                Type = 1 // CheckOut
            };

            // SECUENCIA ESPECÍFICA: CheckIn (20:50) → CheckOut (05:01)
            var checkIn2050 = new DateTime(2025, 9, 2, 20, 50, 0);
            sequences.Add(CreateEvent("test001", checkIn2050, nightCheckInSchedule, EventType.CheckIn, null));

            var checkOut0501 = new DateTime(2025, 9, 3, 5, 1, 0);
            var prevCheckIn = new PrevEventContext { TimestampLocal = checkIn2050, EventType = EventType.CheckIn };
            sequences.Add(CreateEvent("test001", checkOut0501, nightCheckOutSchedule, EventType.CheckOut, prevCheckIn));

            // Más ejemplos de secuencias nocturnas completas
            var baseDate = new DateTime(2025, 9, 1);
            for (int i = 0; i < 20; i++)
            {
                var day = baseDate.AddDays(i);
                
                // CheckIn entre 20:30 y 22:30
                var ciHour = 20 + _random.Next(0, 3);
                var ciMinute = _random.Next(0, 60);
                var dayCheckIn = new DateTime(day.Year, day.Month, day.Day, ciHour, ciMinute, 0);
                
                sequences.Add(CreateEvent($"night_emp_{i}", dayCheckIn, nightCheckInSchedule, EventType.CheckIn, null));
                
                // CheckOut entre 04:30 y 05:30 al día siguiente
                var coHour = 4 + _random.Next(0, 2);
                var coMinute = _random.Next(30, 60);
                var nextDayCheckOut = new DateTime(day.Year, day.Month, day.Day + 1, coHour, coMinute, 0);
                
                var prevNightCheckIn = new PrevEventContext { TimestampLocal = dayCheckIn, EventType = EventType.CheckIn };
                sequences.Add(CreateEvent($"night_emp_{i}", nextDayCheckOut, nightCheckOutSchedule, EventType.CheckOut, prevNightCheckIn));
            }

            Console.WriteLine($"🌙 Secuencias nocturnas agregadas: {sequences.Count}");
            return sequences;
        }
    }
}
