using WorkShiftML.Infrastructure;
using WorkShiftML.Training;
using WorkShiftML.Features;

namespace WorkShiftML.Commands
{
    public static class TrainingCommand
    {
        public static async Task GenerateAndTrainAsync()
        {
            Console.WriteLine("🚀 Iniciando proceso de entrenamiento...\n");

            try
            {
                // 1. Configurar paths
                var csvPath = Path.Combine(AppContext.BaseDirectory, "Data", "WorkingHours.csv");
                var featuresCsvPath = Path.Combine(AppContext.BaseDirectory, "Data", "features.csv");
                var modelPath = Path.Combine(AppContext.BaseDirectory, "models", "attendance_model.zip");

                Console.WriteLine($"📂 CSV Horarios: {csvPath}");
                Console.WriteLine($"📂 Features CSV: {featuresCsvPath}");
                Console.WriteLine($"📂 Modelzo: {modelPath}");
                Console.WriteLine();

                // 2. Crear repositorio
                var repo = new CsvWorkingHoursRepository(csvPath);

                // 3. Generar datos sintéticos
                Console.WriteLine("🎲 Generando datos sintéticos...");
                var generator = new SyntheticDataGenerator(repo, seed: 42);
                var events = await generator.GenerateAsync(
                    employeeCount: 30,   // 30 empleados
                    daysPerEmployee: 45, // 45 días c/u = ~1350 eventos
                    outputCsvPath: featuresCsvPath);

                Console.WriteLine($"✅ Generados {events.Count} eventos\n");

                // 4. Entrenar modelo
                Console.WriteLine("🧠 Entrenando modelo de Machine Learning...");
                Directory.CreateDirectory(Path.GetDirectoryName(modelPath)!);
                
                var model = Trainer.Train(featuresCsvPath, modelPath);
                Console.WriteLine("✅ Modelo entrenado y guardado\n");

                // 5. Estadísticas básicas
                ShowTrainingStats(events);

                Console.WriteLine("🎉 ¡Entrenamiento completado exitosamente!");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Error durante el entrenamiento: {ex.Message}");
                Console.WriteLine($"Stack trace: {ex.StackTrace}");
            }
        }

        private static void ShowTrainingStats(List<AttendanceEventRow> events)
        {
            Console.WriteLine("📊 Estadísticas de entrenamiento:");
            
            var labelCounts = events
                .GroupBy(e => e.Label)
                .ToDictionary(g => g.Key, g => g.Count());

            foreach (var (label, count) in labelCounts.OrderByDescending(x => x.Value))
            {
                var percentage = (count * 100.0 / events.Count);
                Console.WriteLine($"   {label}: {count} eventos ({percentage:F1}%)");
            }

            var employeeCount = events.Select(e => e.EmployeeId).Distinct().Count();
            var scheduleCount = events.Select(e => e.DynamicScheduleId).Distinct().Count();
            var dateRange = events.Max(e => e.TimestampLocal) - events.Min(e => e.TimestampLocal);

            Console.WriteLine($"   Empleados: {employeeCount}");
            Console.WriteLine($"   Horarios diferentes: {scheduleCount}");
            Console.WriteLine($"   Rango de fechas: {dateRange.Days} días");
            Console.WriteLine();
        }
    }
}
