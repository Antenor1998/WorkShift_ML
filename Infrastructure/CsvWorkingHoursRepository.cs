using System.Globalization;
using WorkShiftML.Domain;
using WorkShiftML.Inference;

namespace WorkShiftML.Infrastructure
{
    public class CsvWorkingHoursRepository : IWorkingHoursRepository
    {
        private readonly List<WorkingHourDetail> _details;

        public CsvWorkingHoursRepository(string csvPath)
        {
            _details = LoadFromCsv(csvPath);
        }

        public async Task<List<WorkingHourDetail>> GetDetailsByDynamicScheduleAsync(int dynamicScheduleId)
        {
            await Task.Delay(1); // Simula async
            return _details
                .Where(d => d.DynamicScheduleId == dynamicScheduleId)
                .ToList();
        }

        private static List<WorkingHourDetail> LoadFromCsv(string csvPath)
        {
            var details = new List<WorkingHourDetail>();
            
            if (!File.Exists(csvPath))
            {
                Console.WriteLine($"⚠️  CSV no encontrado: {csvPath}");
                return details;
            }

            var lines = File.ReadAllLines(csvPath);
            
            // Skip header
            for (int i = 1; i < lines.Length; i++)
            {
                var parts = lines[i].Split(',');
                if (parts.Length < 13) continue;

                try
                {
                    var detail = new WorkingHourDetail
                    {
                        WorkingHourDetailId = int.Parse(parts[0]),
                        WorkingHourId = int.Parse(parts[1]),
                        DynamicScheduleId = int.Parse(parts[2]),
                        WorkShiftType = int.Parse(parts[3]),
                        DayOfWeekCsv = int.Parse(parts[4]),
                        Type = int.Parse(parts[5]),
                        CheckInHour = decimal.Parse(parts[6], CultureInfo.InvariantCulture),
                        CheckOutHour = decimal.Parse(parts[7], CultureInfo.InvariantCulture),
                        IsRestDay = parts[11].ToLower() == "t",
                        IsOpen = parts[12].ToLower() == "t"
                    };
                    
                    details.Add(detail);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"⚠️  Error parseando línea {i}: {ex.Message}");
                }
            }

            Console.WriteLine($"✅ Cargados {details.Count} detalles de horario desde CSV");
            return details;
        }
    }
}
