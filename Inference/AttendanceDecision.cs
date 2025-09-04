using WorkShiftML.Enums;

namespace WorkShiftML.Inference;

public record AttendanceDecision {
    public bool Success { get; init; }
    public string? Message { get; init; }
    public EventType? Type { get; init; }
    public int? WorkingHourDetailId { get; init; }
    public float Confidence { get; init; }
    public bool UsedFallback { get; init; }
    public EventCorrection? SuggestedCorrection { get; init; }

    public static AttendanceDecision Ok(EventType type, int detailId, float confidence, bool usedFallback) =>
        new() { Success = true, Type = type, WorkingHourDetailId = detailId, Confidence = confidence, UsedFallback = usedFallback };

    public static AttendanceDecision Ambiguous(string msg) =>
        new() { Success = false, Message = msg, Confidence = 0f };
}

/// <summary>
/// Información sobre una corrección sugerida para un evento anterior
/// </summary>
public record EventCorrection
{
    public EventType PreviousEventShouldBe { get; init; }
    public int? PreviousScheduleShouldBe { get; init; }
    public string Reason { get; init; } = string.Empty;
}

/// <summary>
/// Resultado del análisis de consistencia de secuencia de eventos
/// </summary>
public record SequenceAnalysisResult
{
    public bool RequiresCorrection { get; init; }
    public EventType? SuggestedPreviousEventType { get; init; }
    public int? SuggestedPreviousScheduleId { get; init; }
    public EventType? SuggestedCurrentEventType { get; init; }
    public int? SuggestedCurrentScheduleId { get; init; }
    public string CorrectionReason { get; init; } = string.Empty;
}