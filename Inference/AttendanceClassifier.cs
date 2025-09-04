using Microsoft.ML;
using WorkShiftML.Domain;
using WorkShiftML.Enums;
using WorkShiftML.Features;

namespace WorkShiftML.Inference;

public class AttendanceClassifier {
    private readonly MLContext _ml;
    private readonly ITransformer _model;
    private readonly PredictionEngine<AttendanceEventRow, AttendancePrediction> _engine;

    public AttendanceClassifier(ITransformer model)
    {
        _ml = new MLContext();
        _model = model;
        _engine = _ml.Model.CreatePredictionEngine<AttendanceEventRow, AttendancePrediction>(_model);
    }

    public (EventType Type, float Confidence) Predict(AttendanceEventRow features, float defaultConfidence = 0.0f)
    {
        var pred = _engine.Predict(features);
        if (pred.Score is null || pred.Score.Length == 0) return (EventType.CheckIn, defaultConfidence);

        // Mapeo: orden de etiquetas es el aprendido; para seguridad, toma la max prob
        var maxIdx = Array.IndexOf(pred.Score, pred.Score.Max());
        var label = pred.PredictedLabel;

        var type = label switch
        {
            "CheckIn" => EventType.CheckIn,
            "CheckOut" => EventType.CheckOut,
            "LunchIn" => EventType.LunchIn,
            "LunchOut" => EventType.LunchOut,
            _ => EventType.CheckIn
        };

        return (type, pred.Score[maxIdx]);
    }

    // Scoring para elegir el WorkingHourDetail más probable dado el tipo
    public static double ScoreDetailSelection(EventType predictedType, DateTime t, WorkingHourDetail d)
    {
        var ci = FeatureBuilder.Combine(t.Date, d.CheckInTimeOnly);
        var co = FeatureBuilder.Combine(t.Date, d.CheckOutTimeOnly);
        co = FeatureBuilder.EnsureEndAfterStart(ci, co);
        var (lo, li) = FeatureBuilder.InferLunchStops(ci, co);

        DateTime expected = predictedType switch
        {
            EventType.CheckIn => ci,
            EventType.CheckOut => co,
            EventType.LunchIn => li,
            EventType.LunchOut => lo,
            _ => ci
        };

        var dist = Math.Abs((t - expected).TotalMinutes);
        var inside = FeatureBuilder.InsideWindow(t, ci, co);
        var penalty = inside ? 0 : 60; // Reducido para dar más flexibilidad a nocturnos
        
        // Bonificación especial para turnos nocturnos si el tiempo está cerca
        if (IsNightShift(d) && IsNightTime(t))
        {
            penalty = penalty / 2; // Reduce penalización para turnos nocturnos
        }
        
        return dist + penalty;
    }
    
    private static bool IsNightShift(WorkingHourDetail d)
    {
        // Detecta si es turno nocturno (entrada después de 20:00 o salida antes de 8:00)
        return d.CheckInHour >= 20m || d.CheckOutHour <= 8m;
    }
    
    private static bool IsNightTime(DateTime t)
    {
        // Considera horario nocturno entre 20:00 y 8:00
        var hour = t.Hour;
        return hour >= 20 || hour <= 8;
    }
}