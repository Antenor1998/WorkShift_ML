using Microsoft.ML;
using WorkShiftML.Features;
using WorkShiftML.Inference;
using WorkShiftML.Infrastructure;
using WorkShiftML.Enums;

namespace WorkShiftML
{
    public static class TestModel
    {
        public static async Task RunTestsAsync()
        {
            Console.WriteLine("🧪 Probando el modelo entrenado...");
            Console.WriteLine(new string('=', 50));

            try {
                // 1. Cargar el modelo
                var modelPath = Path.Combine(AppContext.BaseDirectory, "models", "attendance_model.zip");
                if (!File.Exists(modelPath))
                {
                    Console.WriteLine($"❌ Modelo no encontrado en: {modelPath}");
                    return;
                }

                var ml = new MLContext();
                ITransformer model;
                using (var fs = File.OpenRead(modelPath))
                {
                    model = ml.Model.Load(fs, out _);
                }

                var classifier = new AttendanceClassifier(model);

                // 2. Configurar el repositorio
                var csvPath = Path.Combine(AppContext.BaseDirectory, "Data", "WorkingHours.csv");
                var repo = new CsvWorkingHoursRepository(csvPath);
                var service = new AttendanceService(classifier, repo);

                Console.WriteLine("✅ Modelo y servicios cargados correctamente");
                Console.WriteLine();

                // 3. Casos de prueba
                // await TestCase1_MorningCheckIn(service);
                // await TestCase2_LunchOut(service);
                // await TestCase3_AfternoonCheckOut(service);
                await TestCase4_NightShift(service);
                // await TestCase5_Sequence(service);
                
                // // Casos adicionales para mejores pruebas
                // await TestCase6_EarlyMorning(service);
                // await TestCase7_LateEvening(service);

                Console.WriteLine();
                Console.WriteLine("🎉 ¡Todas las pruebas completadas!");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error: {ex.Message}");
            }
        }

        private static async Task TestCase1_MorningCheckIn(AttendanceService service)
        {
            Console.WriteLine("📋 Caso 1: Llegada matutina - Turno diurno (8:15 AM)");
            
            var result = await service.ClassifyAsync(
                employeeId: "test_emp_001",
                dynamicScheduleId: 8,
                timestampLocal: new DateTime(2025, 9, 4, 8, 15, 0), // 8:15 AM - más realista para turno diurno
                prev: null
            );

            PrintResult(result);
        }

        private static async Task TestCase2_LunchOut(AttendanceService service) {
            Console.WriteLine("📋 Caso 2: Salida a almorzar (12:30 PM)");

            var prevCheckIn = new PrevEventContext {
                TimestampLocal = new DateTime(2025, 9, 4, 8, 5, 0),
                EventType = EventType.CheckIn
            };

            var result = await service.ClassifyAsync(
                employeeId: "test_emp_001",
                dynamicScheduleId: 8,
                timestampLocal: new DateTime(2025, 9, 4, 12, 30, 0), // 12:30 PM
                prev: prevCheckIn
            );

            PrintResult(result);
        }

        private static async Task TestCase3_AfternoonCheckOut(AttendanceService service)
        {
            Console.WriteLine("📋 Caso 3: Salida de la tarde (5:15 PM)");

            var prevLunchIn = new PrevEventContext {
                TimestampLocal = new DateTime(2025, 9, 4, 13, 15, 0),
                EventType = EventType.LunchIn
            };

            var result = await service.ClassifyAsync(
                employeeId: "test_emp_001",
                dynamicScheduleId: 8,
                timestampLocal: new DateTime(2025, 9, 4, 17, 15, 0), // 5:15 PM
                prev: prevLunchIn
            );

            PrintResult(result);
        }

        private static async Task TestCase4_NightShift(AttendanceService service) {
            Console.WriteLine("📋 Caso 4: Turno nocturno - Análisis de secuencia");

            // PRIMER EVENTO: 21:40 (debería detectar como CheckOut diurno inicialmente)
            var result = await service.ClassifyAsync(
                employeeId: "test_emp_002",
                dynamicScheduleId: 8,
                timestampLocal: new DateTime(2025, 9, 4, 21, 30, 0), // 9:30 PM
                prev: null
            );

            PrintResult(result);

            // SEGUNDO EVENTO: 05:15 (debería detectar inconsistencia y sugerir corrección)
            var prevCheck = new PrevEventContext {
                TimestampLocal = new DateTime(2025, 9, 4, 21, 30, 0), 
                EventType = result.Type
            };

            Console.WriteLine("🔍 === ANÁLISIS DE SECUENCIA ===");
            result = await service.ClassifyAsync(
                employeeId: "test_emp_002",
                dynamicScheduleId: 8,
                timestampLocal: new DateTime(2025, 9, 5, 05, 15, 0), // 5:15 AM
                prev: prevCheck
            );

            PrintResult(result);

            // Verificar si se detectó corrección
            if (result.SuggestedCorrection != null) {
                Console.WriteLine("🎯 ¡CORRECCIÓN DETECTADA!");
                Console.WriteLine($"   El evento anterior debería ser: {result.SuggestedCorrection.PreviousEventShouldBe}");
                if (result.SuggestedCorrection.PreviousScheduleShouldBe.HasValue)
                    Console.WriteLine($"   Horario anterior debería ser: ID={result.SuggestedCorrection.PreviousScheduleShouldBe}");
                Console.WriteLine($"   Razón: {result.SuggestedCorrection.Reason}");
            } else {
                Console.WriteLine("⚠️ No se detectó corrección automática");
            }

            // TERCER EVENTO: Simular CheckIn del día siguiente
            prevCheck = new PrevEventContext {
                TimestampLocal = new DateTime(2025, 9, 5, 05, 15, 0),
                EventType = EventType.CheckOut
            };

            result = await service.ClassifyAsync(
                employeeId: "test_emp_002",
                dynamicScheduleId: 8,
                timestampLocal: new DateTime(2025, 9, 5, 22, 10, 0), // 9:40 PM siguiente día
                prev: prevCheck
            );

            PrintResult(result);
        }

        private static async Task TestCase5_Sequence(AttendanceService service)
        {
            Console.WriteLine("📋 Caso 5: Secuencia completa de un día");

            var events = new[]
            {
                new { Time = new DateTime(2025, 9, 4, 8, 15, 0), Description = "Llegada" },
                new { Time = new DateTime(2025, 9, 4, 12, 0, 0), Description = "Salida almuerzo" },
                new { Time = new DateTime(2025, 9, 4, 13, 0, 0), Description = "Regreso almuerzo" },
                new { Time = new DateTime(2025, 9, 4, 17, 30, 0), Description = "Salida final" }
            };

            PrevEventContext? prevContext = null;

            foreach (var evt in events)
            {
                var result = await service.ClassifyAsync(
                    employeeId: "test_emp_003",
                    dynamicScheduleId: 8,
                    timestampLocal: evt.Time,
                    prev: prevContext
                );

                Console.WriteLine($"   ===> {evt.Description} ({evt.Time:HH:mm}) → {result.Type} ({result.Confidence:F1}%)");

                // Actualizar contexto para el siguiente evento
                if (result.Success && result.Type.HasValue)
                {
                    prevContext = new PrevEventContext
                    {
                        TimestampLocal = evt.Time,
                        EventType = result.Type.Value
                    };
                }
            }
            Console.WriteLine();
        }

        private static async Task TestCase6_EarlyMorning(AttendanceService service)
        {
            Console.WriteLine("📋 Caso 6: Muy temprano - Fin de turno nocturno (4:45 AM)");

            var result = await service.ClassifyAsync(
                employeeId: "test_emp_night",
                dynamicScheduleId: 8,
                timestampLocal: new DateTime(2025, 9, 4, 4, 45, 0), // 4:45 AM
                prev: new PrevEventContext
                {
                    TimestampLocal = new DateTime(2025, 9, 3, 22, 15, 0), // CheckIn la noche anterior
                    EventType = EventType.CheckIn
                }
            );

            PrintResult(result);
        }

        private static async Task TestCase7_LateEvening(AttendanceService service)
        {
            Console.WriteLine("📋 Caso 7: Tarde en la noche - Inicio turno nocturno (21:45 PM)");

            var result = await service.ClassifyAsync(
                employeeId: "test_emp_night2",
                dynamicScheduleId: 8,
                timestampLocal: new DateTime(2025, 9, 4, 21, 45, 0), // 9:45 PM
                prev: null
            );

            PrintResult(result);
        }

        private static void PrintResult(WorkShiftML.Inference.AttendanceDecision result)
        {
            Console.WriteLine($"   🔮 Predicción: {result.Type}");
            Console.WriteLine($"   📊 Confianza: {result.Confidence:F2}%");
            Console.WriteLine($"   ✅ Éxito: {result.Success}");
            if (result.WorkingHourDetailId.HasValue)
                Console.WriteLine($"   🆔 Detail ID: {result.WorkingHourDetailId.Value}");
            if (!string.IsNullOrEmpty(result.Message))
                Console.WriteLine($"   💬 Mensaje: {result.Message}");
            if (result.UsedFallback)
                Console.WriteLine($"   ⚠️  Usó fallback");
            Console.WriteLine();
        }
    }
}
