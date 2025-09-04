using Microsoft.ML.Data;

namespace WorkShiftML.Features 
{
    // Clase simple para cargar desde CSV en ML.NET
    public class AttendanceEventRowML 
    {
        [LoadColumn(0)]
        public string EmployeeId { get; set; } = "";
        [LoadColumn(1)]
        public float WorkingHourDetailId { get; set; }
        [LoadColumn(2)]
        public float WorkingHourId { get; set; }
        [LoadColumn(3)]
        public float DynamicScheduleId { get; set; }
        [LoadColumn(4)]
        public string TimestampLocal { get; set; } = "";

        // Features
        [LoadColumn(5)]
        public float Dow { get; set; }
        [LoadColumn(6)]
        public float Hour { get; set; }
        [LoadColumn(7)]
        public float HourSin { get; set; }
        [LoadColumn(8)]
        public float HourCos { get; set; }
        [LoadColumn(9)]
        public float IsWeekend { get; set; }
        [LoadColumn(10)]
        public float InsideWorkWindow { get; set; }
        [LoadColumn(11)]
        public float DeltaStartMin { get; set; }
        [LoadColumn(12)]
        public float DeltaEndMin { get; set; }
        [LoadColumn(13)]
        public float NearLunchInMin { get; set; }
        [LoadColumn(14)]
        public float NearLunchOutMin { get; set; }
        [LoadColumn(15)]
        public float MinutesSincePrev { get; set; }
        [LoadColumn(16)]
        public float Prev_CheckIn { get; set; }
        [LoadColumn(17)]
        public float Prev_CheckOut { get; set; }
        [LoadColumn(18)]
        public float Prev_LunchIn { get; set; }
        [LoadColumn(19)]
        public float Prev_LunchOut { get; set; }

        // Label para entrenamiento
        [LoadColumn(20)]
        public string Label { get; set; } = "";
    }
}
