using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace WorkShiftML.Domain
{
    public class WorkingHourDetail
    {
        public int WorkingHourDetailId { get; set; }
        public int WorkingHourId { get; set; }
        public int DynamicScheduleId { get; set; }
        public int Type { get; set; } // Tipo de horario: 0=Trabajo, 1=Comida

        /// <summary>0=Domingo, 1=Lunes, ... 6=Sábado (como tu CSV)</summary>
        public int DayOfWeekCsv { get; set; }

        /// <summary>Hora de entrada en decimal (14.0 = 14:00)</summary>
        public decimal CheckInHour { get; set; }

        /// <summary>Hora de salida en decimal (21.5 = 21:30)</summary>
        public decimal CheckOutHour { get; set; }

        public bool IsRestDay { get; set; }
        public bool IsOpen { get; set; }
        public int WorkShiftType { get; set; } // si lo usas

        // Helpers
        public TimeOnly CheckInTimeOnly => DecimalHourToTime(CheckInHour);
        public TimeOnly CheckOutTimeOnly => DecimalHourToTime(CheckOutHour);

        public static TimeOnly DecimalHourToTime(decimal h) {
            var hour = (int)h;
            var minutes = (int)Math.Round((h - hour) * 60m, MidpointRounding.AwayFromZero);
            if (minutes == 60) { hour = (hour + 1) % 24; minutes = 0; }
            return new TimeOnly(hour, minutes, 0);
        }
    }
}