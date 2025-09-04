using Microsoft.ML.Data;

namespace WorkShiftML.Features {
    public class AttendanceEventRow {
        // Contexto / llaves (sin atributos para evitar conflicto con TimestampLocal)
        public string EmployeeId { get; set; } = "";
        public int WorkingHourDetailId { get; set; }
        public int WorkingHourId { get; set; }
        public int DynamicScheduleId { get; set; }
        public DateTime TimestampLocal { get; set; }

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

        // Label para entrenamiento (usa nombres legibles)
        [LoadColumn(20)]
        public string Label { get; set; } = ""; // "CheckIn" | "CheckOut" | ...
    }

    public class AttendancePrediction {
        [ColumnName("PredictedLabel")]
        public string PredictedLabel { get; set; } = ""; // "CheckIn" | ...

        public float[] Score { get; set; } = Array.Empty<float>(); // prob por clase
    }
}