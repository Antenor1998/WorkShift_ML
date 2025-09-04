using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WorkShiftML.Domain;
using WorkShiftML.Enums;

namespace WorkShiftML.Features
{
    public class FeatureBuilder
    {
        public static int DayOfWeekBase(DateTime localTime, int thresholdHour = 14)
        {
            var refTime = localTime.Hour < thresholdHour ? localTime.AddDays(-1) : localTime;
            // Python weekday: 0=Mon..6=Sun; queremos 0=Mon..6=Sun
            return (int)refTime.DayOfWeek; // Monday=1 ... but .NET: Sunday=0, Monday=1
                                           // Ajuste: .NET DayOfWeek: Sunday=0, Monday=1, ... Saturday=6
                                           // Para 0=Mon..6=Sun: 
                                           // return (refTime.DayOfWeek == DayOfWeek.Sunday) ? 6 : ((int)refTime.DayOfWeek - 1);
        }

        // Si prefieres 0=Domingo como en tu CSV, mapea fuera.
        public static bool IsWeekend(DateTime dt) => dt.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;

        public static (double hour, double sin, double cos) CircularHour(DateTime t)
        {
            var h = t.Hour + t.Minute / 60.0;
            var angle = 2 * Math.PI * h / 24.0;
            return (h, Math.Sin(angle), Math.Cos(angle));
        }

        public static DateTime Combine(DateTime date, TimeOnly time) =>
            new(date.Year, date.Month, date.Day, time.Hour, time.Minute, time.Second, date.Kind);

        public static double Minutes(DateTime a, DateTime b) => (a - b).TotalMinutes;

        public static DateTime EnsureEndAfterStart(DateTime start, DateTime end)
        {
            if (end < start) end = end.AddDays(1); // cruce nocturno
            return end;
        }

        public static bool InsideWindow(DateTime t, DateTime start, DateTime end, int betaMinutes = 120)
        {
            var s = start.AddMinutes(-betaMinutes);
            var e = end.AddMinutes(betaMinutes);
            if (e < s)
            {
                e = e.AddDays(1);
                if (t < s) t = t.AddDays(1);
            }
            return t >= s && t <= e;
        }

        // Si no tienes lunch explícito, infiere LunchOut y LunchIn
        public static (DateTime lunchOut, DateTime lunchIn) InferLunchStops(DateTime checkIn, DateTime checkOut, double alpha = 0.4, int lunchMinutes = 60)
        {
            var end = EnsureEndAfterStart(checkIn, checkOut);
            var durationMin = (end - checkIn).TotalMinutes;
            var lunchOut = checkIn.AddMinutes(durationMin * alpha);
            var lunchIn = lunchOut.AddMinutes(lunchMinutes);
            return (lunchOut, lunchIn);
        }

        /// <summary>
        /// Construye features para un timestamp dado y un WorkingHourDetail candidato.
        /// prevContext: info del último evento (opcional).
        /// </summary>
        public static AttendanceEventRow BuildFeaturesForDetail(
            string employeeId,
            DateTime timestampLocal,
            WorkingHourDetail detail,
            PrevEventContext? prevContext = null,
            int dayBaseThresholdHour = 14)
        {
            // Mapea CSV (0=Domingo..6=Sábado) a .NET weekday
            // .NET Sunday=0 ... Saturday=6
            var csvDow = detail.DayOfWeekCsv;
            var targetNetDow = csvDow switch
            {
                0 => DayOfWeek.Sunday,
                1 => DayOfWeek.Monday,
                2 => DayOfWeek.Tuesday,
                3 => DayOfWeek.Wednesday,
                4 => DayOfWeek.Thursday,
                5 => DayOfWeek.Friday,
                6 => DayOfWeek.Saturday,
                _ => DayOfWeek.Sunday
            };

            // Tiempos esperados
            var ci = Combine(timestampLocal.Date, detail.CheckInTimeOnly);
            var co = Combine(timestampLocal.Date, detail.CheckOutTimeOnly);
            co = EnsureEndAfterStart(ci, co);

            // Lunch inferido
            var (lunchOut, lunchIn) = InferLunchStops(ci, co);

            var (h, s, c) = CircularHour(timestampLocal);
            var dowBase = DayOfWeekBase(timestampLocal, dayBaseThresholdHour);

            var inside = InsideWindow(timestampLocal, ci, co) ? 1f : 0f;

            var dci = (float)Minutes(timestampLocal, ci);
            var dco = (float)Minutes(timestampLocal, co);
            var dlin = (float)Math.Abs(Minutes(timestampLocal, lunchIn));
            var dlout = (float)Math.Abs(Minutes(timestampLocal, lunchOut));

            float mSincePrev = -1;
            float pCi = 0, pCo = 0, pLi = 0, pLo = 0;
            if (prevContext is not null && prevContext.TimestampLocal.HasValue)
            {
                mSincePrev = (float)Minutes(timestampLocal, prevContext.TimestampLocal.Value);
                switch (prevContext.EventType)
                {
                    case EventType.CheckIn: pCi = 1; break;
                    case EventType.CheckOut: pCo = 1; break;
                    case EventType.LunchIn: pLi = 1; break;
                    case EventType.LunchOut: pLo = 1; break;
                }
            }

            return new AttendanceEventRow
            {
                EmployeeId = employeeId,
                WorkingHourDetailId = detail.WorkingHourDetailId,
                WorkingHourId = detail.WorkingHourId,
                DynamicScheduleId = detail.DynamicScheduleId,
                TimestampLocal = timestampLocal,

                Dow = dowBase,
                Hour = (float)h,
                HourSin = (float)s,
                HourCos = (float)c,
                IsWeekend = IsWeekend(timestampLocal) ? 1f : 0f,
                InsideWorkWindow = inside,
                DeltaStartMin = dci,
                DeltaEndMin = dco,
                NearLunchInMin = dlin,
                NearLunchOutMin = dlout,
                MinutesSincePrev = mSincePrev,
                Prev_CheckIn = pCi,
                Prev_CheckOut = pCo,
                Prev_LunchIn = pLi,
                Prev_LunchOut = pLo,

                Label = "" // en inferencia va vacío; en training lo llenas
            };
        }
    }
}


public class PrevEventContext
{
    public DateTime? TimestampLocal { get; set; }
    public EventType? EventType { get; set; }
}