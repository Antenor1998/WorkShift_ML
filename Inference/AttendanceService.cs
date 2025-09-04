using WorkShiftML.Domain;
using WorkShiftML.Enums;
using WorkShiftML.Features;

namespace WorkShiftML.Inference
{
    public class AttendanceService
    {
        private readonly AttendanceClassifier _clf;

        // Inyecta una forma de obtener WorkingHourDetails por DynamicScheduleId
        private readonly IWorkingHoursRepository _repo;

        // Umbrales ajustados para diferentes tipos de turnos
        private const float ConfidenceThreshold = 0.55f; // Reducido para más intervención manual
        private const double AssignThreshold = 200.0;    // Reducido para ser más estricto
        private const double NightShiftAssignThreshold = 1500.0; // Aumentado para nocturnos (era 800.0)
        private const double AfternoonShiftAssignThreshold = 300.0; // Reducido para vespertinos

        public AttendanceDecision? LastDecision { get; private set; }

        public AttendanceService(AttendanceClassifier clf, IWorkingHoursRepository repo) {
            _clf = clf;
            _repo = repo;
        }

        public async Task<AttendanceDecision> ClassifyAsync(
            string employeeId,
            int dynamicScheduleId,
            DateTime timestampLocal,
            PrevEventContext? prev = null) {
            // 1) Candidatos por día (considera cruce nocturno si lo requieres)
            var candidates = await _repo.GetDetailsByDynamicScheduleAsync(dynamicScheduleId);
            if (candidates.Count == 0)
                return AttendanceDecision.Ambiguous("No hay detalles de horario para el dynamicSchedule.");

            // Filtra por día aproximado (mismo día de la semana del timestamp, y opcional vecinos)
            var dotNetDow = timestampLocal.DayOfWeek; // Sunday..Saturday
            var dayMatches = candidates
                .Where(d => MapCsvToDotNet(d.DayOfWeekCsv) == dotNetDow)
                .ToList();
            if (dayMatches.Count == 0) dayMatches = candidates; // fallback

            // DEBUG: Mostrar candidatos disponibles
            Console.WriteLine($"🔧 DEBUG Candidatos para día {dotNetDow}:");
            foreach (var c in dayMatches.Take(5))
            {
                Console.WriteLine($"  ID={c.WorkingHourDetailId}: {c.CheckInHour:F1}-{c.CheckOutHour:F1}");
            }

            // 2) Construye features para el "mejor candidato provisional" (el más cercano a cualquier expected)
            WorkingHourDetail provisional = PickProvisionalDetail(timestampLocal, dayMatches, prev);

            // DEBUG: Mostrar qué horario seleccionó
            Console.WriteLine($"🔧 DEBUG Horario seleccionado: ID={provisional.WorkingHourDetailId}, {provisional.CheckInHour:F1}-{provisional.CheckOutHour:F1}");

            var features = FeatureBuilder.BuildFeaturesForDetail(employeeId, timestampLocal, provisional, prev);

            // 3) Predice clase
            var (predType, confidence) = _clf.Predict(features);

            // 🧠 LÓGICA DE NEGOCIO INTELIGENTE: Corregir predicciones incorrectas
            var correctedPrediction = ApplyBusinessLogic(predType, confidence, timestampLocal, provisional, prev);
            predType = correctedPrediction.eventType;
            confidence = correctedPrediction.confidence;

            // ⚡ ANÁLISIS DE CONSISTENCIA TEMPORAL: Verificar si necesitamos corregir eventos anteriores
            var sequenceAnalysis = AnalyzeSequenceConsistency(predType, timestampLocal, provisional, prev, dayMatches);
            if (sequenceAnalysis.RequiresCorrection)
            {
                Console.WriteLine($"🔄 CORRECCIÓN RETROSPECTIVA SUGERIDA:");
                Console.WriteLine($"   📝 Evento anterior debería ser: {sequenceAnalysis.SuggestedPreviousEventType}");
                Console.WriteLine($"   📅 Horario anterior debería ser: ID={sequenceAnalysis.SuggestedPreviousScheduleId}");
                Console.WriteLine($"   📊 Razón: {sequenceAnalysis.CorrectionReason}");
                
                // 🎯 CORRECCIÓN ADICIONAL: Si es un turno nocturno completo, corregir también el evento actual
                var finalPrediction = predType;
                var finalScheduleId = provisional.WorkingHourDetailId;
                
                if (sequenceAnalysis.SuggestedCurrentEventType.HasValue)
                {
                    finalPrediction = sequenceAnalysis.SuggestedCurrentEventType.Value;
                    Console.WriteLine($"   🔧 Evento actual corregido a: {finalPrediction}");
                }
                
                if (sequenceAnalysis.SuggestedCurrentScheduleId.HasValue)
                {
                    finalScheduleId = sequenceAnalysis.SuggestedCurrentScheduleId.Value;
                    Console.WriteLine($"   🔧 Horario actual corregido a: ID={finalScheduleId}");
                }
                
                // Crear resultado con información de corrección
                AttendanceDecision resultWithCorrection;
                
                if (sequenceAnalysis.SuggestedPreviousEventType.HasValue)
                {
                    var correctionInfo = new EventCorrection
                    {
                        PreviousEventShouldBe = sequenceAnalysis.SuggestedPreviousEventType.Value,
                        PreviousScheduleShouldBe = sequenceAnalysis.SuggestedPreviousScheduleId,
                        Reason = sequenceAnalysis.CorrectionReason
                    };
                    
                    resultWithCorrection = new AttendanceDecision
                    {
                        Success = true,
                        Type = finalPrediction,
                        WorkingHourDetailId = finalScheduleId,
                        Confidence = confidence,
                        UsedFallback = false,
                        Message = $"CORRECCIÓN SUGERIDA: {sequenceAnalysis.CorrectionReason}",
                        SuggestedCorrection = correctionInfo
                    };
                }
                else
                {
                    resultWithCorrection = AttendanceDecision.Ok(finalPrediction, finalScheduleId, confidence, usedFallback: false);
                }
                
                LastDecision = resultWithCorrection;
                return resultWithCorrection;
            }

            // Si confianza baja, usar el horario ya seleccionado como fallback
            if (confidence < ConfidenceThreshold) {
                var fallbackScore = AttendanceClassifier.ScoreDetailSelection(predType, timestampLocal, provisional);
                var currentThreshold = GetAppropriateThreshold(timestampLocal.Hour);

                if (fallbackScore > currentThreshold) {
                    var decision = AttendanceDecision.Ambiguous($"Confianza baja ({confidence:F2}) y asignación incierta (score {fallbackScore:F0}).");
                    LastDecision = decision;
                    return decision;
                }

                var fallbackResult = AttendanceDecision.Ok(predType, provisional.WorkingHourDetailId, confidence, usedFallback: true);
                LastDecision = fallbackResult;
                return fallbackResult;
            }

            // 4) Con tipo predicho, asigna detail por score usando el horario ya seleccionado
            var score = AttendanceClassifier.ScoreDetailSelection(predType, timestampLocal, provisional);
            var assignThreshold = GetAppropriateThreshold(timestampLocal.Hour);

            if (score > assignThreshold) {
                var decision = AttendanceDecision.Ambiguous($"Asignación incierta (score {score:F0}). Tipo={predType}, conf={confidence:F2}");
                LastDecision = decision;
                return decision;
            }

            var result = AttendanceDecision.Ok(predType, provisional.WorkingHourDetailId, confidence, usedFallback: false);
            LastDecision = result;
            return result;
        }

        private static (int? detailId, double score) SelectBestDetail(EventType type, DateTime t, List<WorkingHourDetail> candidates) {
            // Usar la misma lógica inteligente que PickProvisionalDetail
            var selected = PickProvisionalDetail(t, candidates, null);
            // Calcular el score específico para el tipo de evento predicho
            var score = AttendanceClassifier.ScoreDetailSelection(type, t, selected);
            return (selected.WorkingHourDetailId, score);
        }

        private static double GetAppropriateThreshold(int hour) {
            // Horarios nocturnos (20:00-07:00)
            if (hour >= 20 || hour <= 7)
                return NightShiftAssignThreshold;

            // Horarios vespertinos (14:00-19:00)
            if (hour >= 14 && hour <= 19)
                return AfternoonShiftAssignThreshold;

            // Horarios diurnos (08:00-13:00)
            return AssignThreshold;
        }

        private static WorkingHourDetail PickProvisionalDetail(DateTime t, List<WorkingHourDetail> candidates, PrevEventContext? prev = null) {
            // NIVEL 1: Filtrar horarios inválidos primero
            var validCandidates = candidates
                .Where(d => !(d.CheckInHour == 0m && d.CheckOutHour == 0m))
                .ToList();
                
            if (!validCandidates.Any())
            {
                Console.WriteLine("⚠️ WARNING: Todos los horarios son inválidos, usando fallback");
                return candidates.FirstOrDefault() ?? throw new InvalidOperationException("No hay candidatos");
            }

            var hour = t.Hour;
            
                    // NIVEL 2: Por tipo de hora (nocturna vs diurna) - MEJORADO
        var currentHour = t.Hour;
        
        // ZONA CRÍTICA: Madrugada (5:00-9:00) - Evaluar tanto nocturnos como diurnos
        if (currentHour >= 5 && currentHour <= 9) {
            Console.WriteLine($"🌅 Zona crítica madrugada ({currentHour:D2}:xx) - Evaluando turnos nocturnos y diurnos");

            var nightShifts = validCandidates.Where(d => IsNightShift(d)).ToList();
            var dayShifts = validCandidates.Where(d => !IsNightShift(d)).ToList();

            // 🧠 LÓGICA MEJORADA: Considerar contexto del evento previo
            if (prev?.TimestampLocal.HasValue == true) {
                // Si el evento previo fue nocturno, priorizar turnos nocturnos
                if (IsNightHourEvent(prev.TimestampLocal.Value)) {
                    Console.WriteLine($"🌙 CONTEXTO: Evento previo fue nocturno ({prev.TimestampLocal:HH:mm}) - Priorizando turnos nocturnos");
                    if (nightShifts.Any()) {
                        Console.WriteLine($"✅ Seleccionando turno nocturno por contexto previo");
                        return PickBestFromCandidates(t, nightShifts, prev);
                    }
                }
                // Si el evento previo fue diurno, priorizar turnos diurnos
                else if (IsDayHourEvent(prev.TimestampLocal.Value)) {
                    Console.WriteLine($"☀️ CONTEXTO: Evento previo fue diurno ({prev.TimestampLocal:HH:mm}) - Priorizando turnos diurnos");
                    if (dayShifts.Any()) {
                        Console.WriteLine($"✅ Seleccionando turno diurno por contexto previo");
                        return PickBestFromCandidates(t, dayShifts, prev);
                    }
                }
            }

            // Si no hay contexto o no se puede determinar, evaluar ambos tipos por distancia
            var bestNight = nightShifts.Any() ? 
                PickBestFromCandidates(t, nightShifts, prev) : null;
            var bestDay = dayShifts.Any() ? 
                PickBestFromCandidates(t, dayShifts, prev) : null;
                
            // Comparar y seleccionar el mejor
            if (bestNight != null && bestDay != null)
            {
                var nightDist = CalculateMinDistance(t, bestNight);
                var dayDist = CalculateMinDistance(t, bestDay);
                
                if (dayDist < nightDist)
                {
                    Console.WriteLine($"✅ Seleccionado turno diurno (distancia {dayDist:F0} vs {nightDist:F0})");
                    return bestDay;
                }
                else
                {
                    Console.WriteLine($"✅ Seleccionado turno nocturno (distancia {nightDist:F0} vs {dayDist:F0})");
                    return bestNight;
                }
            }
            
            return bestNight ?? bestDay ?? validCandidates.First();
        }
        else if (currentHour >= 22 || currentHour <= 4) // Hora netamente nocturna (22:00-04:00)
        {
            var nightShifts = validCandidates.Where(d => IsNightShift(d)).ToList();
            if (nightShifts.Any())
            {
                Console.WriteLine($"🌙 Seleccionando entre {nightShifts.Count} turnos nocturnos para hora {currentHour:D2}:xx");
                return PickBestFromCandidates(t, nightShifts, prev);
            }
            else
            {
                Console.WriteLine($"⚠️ No hay turnos nocturnos, usando todos los válidos para hora {currentHour:D2}:xx");
            }
        }
        else // Hora netamente diurna (10:00-21:00)
        {
            var dayShifts = validCandidates.Where(d => !IsNightShift(d)).ToList();
            if (dayShifts.Any())
            {
                Console.WriteLine($"☀️ Seleccionando entre {dayShifts.Count} turnos diurnos para hora {currentHour:D2}:xx");
                return PickBestFromCandidates(t, dayShifts, prev);
            }
            Console.WriteLine($"⚠️ No hay turnos diurnos, usando todos los válidos para hora {currentHour:D2}:xx");
        }
            
            // NIVEL 3: Fallback con todos los válidos
            Console.WriteLine($"🔄 Fallback: seleccionando entre {validCandidates.Count} horarios válidos");
            return PickBestFromCandidates(t, validCandidates, prev);
        }

        private static WorkingHourDetail PickBestFromCandidates(DateTime t, List<WorkingHourDetail> candidates, PrevEventContext? prev = null)
        {
            // NIVEL 4: Selección inteligente con cálculo de distancia mejorado
            WorkingHourDetail? best = null;
            double bestDist = double.MaxValue;
            
            Console.WriteLine($"🔍 Evaluando {candidates.Count} candidatos para {t:HH:mm}:");

            foreach (var d in candidates)
            {
                var ci = FeatureBuilder.Combine(t.Date, d.CheckInTimeOnly);
                var co = FeatureBuilder.Combine(t.Date, d.CheckOutTimeOnly);
                co = FeatureBuilder.EnsureEndAfterStart(ci, co);
                var (lo, li) = FeatureBuilder.InferLunchStops(ci, co);

                // Calcular distancia a cada marca temporal
                var distances = new[] 
                {
                    ("CheckIn", Math.Abs((t - ci).TotalMinutes)),
                    ("CheckOut", Math.Abs((t - co).TotalMinutes)),
                    ("LunchOut", Math.Abs((t - lo).TotalMinutes)),
                    ("LunchIn", Math.Abs((t - li).TotalMinutes))
                };

                var minDistance = distances.Min(x => x.Item2);
                var closestEvent = distances.First(x => x.Item2 == minDistance).Item1;

                Console.WriteLine($"  ID={d.WorkingHourDetailId}: {d.CheckInHour:F1}-{d.CheckOutHour:F1} " +
                                $"→ distancia={minDistance:F0}min (más cerca de {closestEvent})");

                // LÓGICA ESPECIAL: Si no hay contexto previo, priorizar turnos donde el timestamp está cerca del CheckIn
                if (prev == null)
                {
                    var checkInDistance = Math.Abs((t - ci).TotalMinutes);
                    // Si está dentro de 60 minutos del CheckIn, darle prioridad
                    if (checkInDistance <= 60 && closestEvent == "CheckIn")
                    {
                        Console.WriteLine($"    🎯 PRIORIDAD: CheckIn a {checkInDistance:F0}min (sin contexto previo)");
                        minDistance = checkInDistance * 0.1; // Reducir drásticamente para priorizarlo
                    }
                }

                if (minDistance < bestDist)
                {
                    bestDist = minDistance;
                    best = d;
                }
            }

            var selected = best ?? candidates.First();
            Console.WriteLine($"✅ Seleccionado: ID={selected.WorkingHourDetailId} " +
                            $"({selected.CheckInHour:F1}-{selected.CheckOutHour:F1}) " +
                            $"con distancia {bestDist:F0} minutos");
                            
            return selected;
        }

        private static double CalculateMinDistance(DateTime timestamp, WorkingHourDetail schedule)
        {
            var ci = FeatureBuilder.Combine(timestamp.Date, schedule.CheckInTimeOnly);
            var co = FeatureBuilder.Combine(timestamp.Date, schedule.CheckOutTimeOnly);
            co = FeatureBuilder.EnsureEndAfterStart(ci, co);
            var (lo, li) = FeatureBuilder.InferLunchStops(ci, co);

            // Calcular distancia a cada marca temporal
            var distances = new[] 
            {
                Math.Abs((timestamp - ci).TotalMinutes),
                Math.Abs((timestamp - co).TotalMinutes),
                Math.Abs((timestamp - lo).TotalMinutes),
                Math.Abs((timestamp - li).TotalMinutes)
            };

            return distances.Min();
        }

        private static bool IsNightShift(WorkingHourDetail schedule)
        {
            // Filtrar horarios inválidos o de descanso
            if (schedule.CheckInHour == 0m && schedule.CheckOutHour == 0m)
                return false;
                
            // MEJORADO: Detección más precisa de turnos nocturnos
            // Caso 1: Entrada nocturna (después de 18:00)
            if (schedule.CheckInHour >= 18m)
                return true;
                
            // Caso 2: Salida temprana (antes de 10:00)  
            if (schedule.CheckOutHour <= 10m)
                return true;
                
            // Caso 3: Cruce de medianoche (salida menor que entrada)
            if (schedule.CheckOutHour < schedule.CheckInHour)
                return true;
                
            return false;
        }

        private static DayOfWeek MapCsvToDotNet(int csvDow) => csvDow switch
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

        private static bool IsLikelyAfternoonShiftCheckIn(DateTime timestamp, List<WorkingHourDetail> candidates)
        {
            var hour = timestamp.Hour;
            
            // Si es entre 12:00 y 15:00, buscar turnos que empiecen por la tarde
            if (hour >= 12 && hour <= 15)
            {
                // Verificar si hay turnos que empiecen entre 13:00 y 16:00
                var afternoonShifts = candidates.Where(c => 
                    c.CheckInHour >= 13m && c.CheckInHour <= 16m  // Entrada entre 1 PM y 4 PM
                ).ToList();

                if (afternoonShifts.Any())
                {
                    // Encontrar el turno vespertino más cercano al timestamp
                    var closestAfternoonShift = afternoonShifts.MinBy(as_ =>
                    {
                        var checkInTime = FeatureBuilder.Combine(timestamp.Date, as_.CheckInTimeOnly);
                        return Math.Abs((timestamp - checkInTime).TotalMinutes);
                    });

                    if (closestAfternoonShift != null)
                    {
                        var checkInTime = FeatureBuilder.Combine(timestamp.Date, closestAfternoonShift.CheckInTimeOnly);
                        var distanceMinutes = Math.Abs((timestamp - checkInTime).TotalMinutes);
                        
                        // Si está dentro de 60 minutos del CheckIn vespertino, probablemente es CheckIn
                        return distanceMinutes <= 60;
                    }
                }
            }

            return false;
        }

        private static bool IsLikelyNightShiftCheckIn(DateTime timestamp, List<WorkingHourDetail> candidates)
        {
            var hour = timestamp.Hour;
            
            // Si es entre 20:00 y 6:00, buscar turnos nocturnos
            if (hour >= 20 || hour <= 6)
            {
                // Verificar si hay turnos nocturnos disponibles
                var nightShifts = candidates.Where(c => 
                    c.CheckInHour >= 20m ||  // Entrada después de 8 PM
                    c.CheckOutHour <= 8m     // Salida antes de 8 AM
                ).ToList();

                if (nightShifts.Any())
                {
                    // Encontrar el turno nocturno más cercano al timestamp
                    var closestNightShift = nightShifts.MinBy(ns =>
                    {
                        var checkInTime = FeatureBuilder.Combine(timestamp.Date, ns.CheckInTimeOnly);
                        return Math.Abs((timestamp - checkInTime).TotalMinutes);
                    });

                    if (closestNightShift != null)
                    {
                        var checkInTime = FeatureBuilder.Combine(timestamp.Date, closestNightShift.CheckInTimeOnly);
                        var distanceMinutes = Math.Abs((timestamp - checkInTime).TotalMinutes);
                        
                        // Si está dentro de 60 minutos del CheckIn nocturno, probablemente es CheckIn
                        return distanceMinutes <= 60;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// <summary>
        /// Analiza la consistencia de la secuencia de eventos y sugiere correcciones retrospectivas
        /// </summary>
        private static SequenceAnalysisResult AnalyzeSequenceConsistency(
            EventType currentPrediction, 
            DateTime currentTimestamp,
            WorkingHourDetail currentSchedule,
            PrevEventContext? prev,
            List<WorkingHourDetail> allSchedules)
        {
            // Si no hay evento previo, no necesitamos corrección
            if (prev?.EventType == null || prev?.TimestampLocal == null)
                return new SequenceAnalysisResult { RequiresCorrection = false };

            var prevEvent = prev.EventType.Value;
            var prevTime = prev.TimestampLocal.Value;
            
            Console.WriteLine($"🔍 ANÁLISIS SECUENCIAL: {prevEvent} ({prevTime:HH:mm}) → {currentPrediction} ({currentTimestamp:HH:mm})");
            
            // 🎯 DEBUG: Mostrar detalles específicos del análisis
            if (prevEvent == EventType.CheckOut)
            {
                var timeDiff = currentTimestamp - prevTime;
                Console.WriteLine($"   ⏰ Diferencia temporal: {timeDiff.TotalHours:F1} horas");
                Console.WriteLine($"   🌙 Hora previa: {prevTime.Hour} (nocturna: {prevTime.Hour >= 20})");
                Console.WriteLine($"   🌅 Hora actual: {currentTimestamp.Hour} (matutina: {currentTimestamp.Hour <= 8})");
            }
            
            // ESCENARIO PRINCIPAL: CheckOut → cualquier evento que sugiera turno nocturno
            if (prevEvent == EventType.CheckOut)
            {
                Console.WriteLine($"⚠️ EVALUANDO PATRÓN: CheckOut → {currentPrediction}");
                
                // Calcular diferencia de tiempo
                var timeDiff = currentTimestamp - prevTime;
                Console.WriteLine($"   Diferencia de tiempo: {timeDiff.TotalHours:F1} horas");
                
                // CONDICIÓN 1: Si la diferencia es entre 6 y 12 horas, es probable un turno nocturno completo
                if (timeDiff.TotalHours >= 6 && timeDiff.TotalHours <= 12)
                {
                    Console.WriteLine($"   ✅ Cumple condición temporal (6-12 horas)");
                    // Buscar horario nocturno que conecte estos eventos
                    var nightSchedule = FindBestNightShiftForSequence(prevTime, currentTimestamp, allSchedules);
                    if (nightSchedule != null)
                    {
                        Console.WriteLine($"✅ Horario nocturno compatible encontrado: ID={nightSchedule.WorkingHourDetailId}");
                        return new SequenceAnalysisResult
                        {
                            RequiresCorrection = true,
                            SuggestedPreviousEventType = EventType.CheckIn,
                            SuggestedPreviousScheduleId = nightSchedule.WorkingHourDetailId,
                            SuggestedCurrentEventType = EventType.CheckOut, // 🎯 CORREGIR EVENTO ACTUAL
                            SuggestedCurrentScheduleId = nightSchedule.WorkingHourDetailId, // 🎯 USAR MISMO HORARIO NOCTURNO
                            CorrectionReason = $"Secuencia CheckOut({prevTime:HH:mm}) → {currentPrediction}({currentTimestamp:HH:mm}) " +
                                             $"sugiere turno nocturno completo. El evento {prevTime:HH:mm} debería ser CheckIn y {currentTimestamp:HH:mm} debería ser CheckOut del horario nocturno ID={nightSchedule.WorkingHourDetailId}."
                        };
                    }
                    else
                    {
                        Console.WriteLine($"❌ No se encontró horario nocturno compatible");
                    }
                }
                else
                {
                    Console.WriteLine($"   ❌ No cumple condición temporal ({timeDiff.TotalHours:F1} horas fuera del rango 6-12)");
                }
                
                // CONDICIÓN 2: Si el evento previo fue tarde en la noche y el actual es temprano en la mañana
                if (prevTime.Hour >= 20 && currentTimestamp.Hour <= 8)
                {
                    Console.WriteLine($"   ✅ Cumple condición nocturna-matutina");
                    var nightSchedule = FindBestNightShiftForSequence(prevTime, currentTimestamp, allSchedules);
                    if (nightSchedule != null)
                    {
                        Console.WriteLine($"✅ Transición nocturna detectada: {prevTime.Hour}:xx → {currentTimestamp.Hour}:xx");
                        return new SequenceAnalysisResult
                        {
                            RequiresCorrection = true,
                            SuggestedPreviousEventType = EventType.CheckIn,
                            SuggestedPreviousScheduleId = nightSchedule.WorkingHourDetailId,
                            SuggestedCurrentEventType = EventType.CheckOut, // 🎯 CORREGIR EVENTO ACTUAL
                            SuggestedCurrentScheduleId = nightSchedule.WorkingHourDetailId, // 🎯 USAR MISMO HORARIO NOCTURNO
                            CorrectionReason = $"Transición nocturna CheckOut({prevTime:HH:mm}) → {currentPrediction}({currentTimestamp:HH:mm}). " +
                                             $"El evento {prevTime:HH:mm} debería ser CheckIn y {currentTimestamp:HH:mm} debería ser CheckOut del turno nocturno."
                        };
                    }
                    else
                    {
                        Console.WriteLine($"❌ No se encontró horario nocturno para transición");
                    }
                }
                else
                {
                    Console.WriteLine($"   ❌ No cumple condición nocturna-matutina (hora previa: {prevTime.Hour}, hora actual: {currentTimestamp.Hour})");
                }
            }
            
            // ESCENARIO 2: CheckIn después de CheckIn → Posible error en el primero
            if (prevEvent == EventType.CheckIn && currentPrediction == EventType.CheckIn)
            {
                // Si hay mucho tiempo entre los CheckIn (más de 8 horas), 
                // el primero probablemente debería haber sido CheckOut
                var timeDiff = (currentTimestamp - prevTime).TotalHours;
                if (timeDiff > 8)
                {
                    Console.WriteLine($"⚠️ CheckIn consecutivos con {timeDiff:F1} horas de diferencia");
                    return new SequenceAnalysisResult
                    {
                        RequiresCorrection = true,
                        SuggestedPreviousEventType = EventType.CheckOut,
                        SuggestedPreviousScheduleId = null, // Usar el horario que ya tenía
                        CorrectionReason = $"Dos CheckIn consecutivos con {timeDiff:F1} horas de diferencia. " +
                                         $"El evento {prevTime:HH:mm} debería ser CheckOut."
                    };
                }
            }
            
            // ESCENARIO 3: Validar transiciones de turnos (día→noche, noche→día)
            if (IsShiftTransition(prevTime, currentTimestamp, prevEvent, currentPrediction))
            {
                var analysis = AnalyzeShiftTransition(prevTime, currentTimestamp, prevEvent, currentPrediction, allSchedules);
                if (analysis.RequiresCorrection)
                    return analysis;
            }
            
            Console.WriteLine($"✅ Secuencia válida: {prevEvent} → {currentPrediction}");
            return new SequenceAnalysisResult { RequiresCorrection = false };
        }

        /// <summary>
        /// Busca el mejor horario nocturno que acomode una secuencia CheckIn → CheckOut
        /// </summary>
        private static WorkingHourDetail? FindBestNightShiftForSequence(
            DateTime checkInTime, 
            DateTime checkOutTime, 
            List<WorkingHourDetail> allSchedules)
        {
            var nightShifts = allSchedules.Where(s => IsNightShift(s)).ToList();
            Console.WriteLine($"🌙 Evaluando {nightShifts.Count} horarios nocturnos para secuencia {checkInTime:HH:mm} → {checkOutTime:HH:mm}");
            
            WorkingHourDetail? bestMatch = null;
            double bestScore = double.MaxValue;
            
            foreach (var schedule in nightShifts)
            {
                // Crear fechas de referencia para el horario
                var scheduleCheckIn = FeatureBuilder.Combine(checkInTime.Date, schedule.CheckInTimeOnly);
                var scheduleCheckOut = FeatureBuilder.Combine(checkOutTime.Date, schedule.CheckOutTimeOnly);
                
                // Ajustar para cruce de medianoche
                if (schedule.CheckOutHour < schedule.CheckInHour)
                    scheduleCheckOut = scheduleCheckOut.AddDays(1);
                
                // Si el checkOut real es al día siguiente pero el checkIn es el mismo día
                if (checkOutTime.Day != checkInTime.Day)
                {
                    // Ajustar fechas
                    scheduleCheckOut = FeatureBuilder.Combine(checkOutTime.Date, schedule.CheckOutTimeOnly);
                }
                
                // Calcular distancias
                var checkInDistance = Math.Abs((checkInTime - scheduleCheckIn).TotalMinutes);
                var checkOutDistance = Math.Abs((checkOutTime - scheduleCheckOut).TotalMinutes);
                
                // Score combinado (priorizamos que ambos eventos estén cerca)
                var combinedScore = checkInDistance + checkOutDistance;
                
                Console.WriteLine($"   ID={schedule.WorkingHourDetailId} ({schedule.CheckInHour:F1}-{schedule.CheckOutHour:F1}): " +
                                $"CheckIn±{checkInDistance:F0}min, CheckOut±{checkOutDistance:F0}min, Score={combinedScore:F0}");
                
                // Si este horario es mejor que el anterior
                if (combinedScore < bestScore)
                {
                    // Verificar que ambos eventos estén dentro de rangos razonables (90 minutos)
                    if (checkInDistance <= 90 && checkOutDistance <= 90)
                    {
                        bestScore = combinedScore;
                        bestMatch = schedule;
                        Console.WriteLine($"      ✅ Nuevo mejor candidato");
                    }
                    else
                    {
                        Console.WriteLine($"      ❌ Fuera de rango aceptable (90min)");
                    }
                }
            }
            
            if (bestMatch != null)
            {
                Console.WriteLine($"🎯 Mejor horario nocturno: ID={bestMatch.WorkingHourDetailId} " +
                                $"({bestMatch.CheckInHour:F1}-{bestMatch.CheckOutHour:F1}) Score={bestScore:F0}");
            }
            else
            {
                Console.WriteLine($"❌ No se encontró horario nocturno compatible");
            }
            
            return bestMatch;
        }

        /// <summary>
        /// Determina si hay una transición entre turnos
        /// </summary>
        private static bool IsShiftTransition(DateTime prevTime, DateTime currentTime, EventType prevEvent, EventType currentEvent)
        {
            // Transición típica: CheckOut de un turno seguido de CheckIn de otro
            if (prevEvent == EventType.CheckOut && currentEvent == EventType.CheckIn)
            {
                var hoursDiff = (currentTime - prevTime).TotalHours;
                // Si hay entre 30 minutos y 16 horas entre eventos, es probable transición de turno
                return hoursDiff >= 0.5 && hoursDiff <= 16;
            }
            
            return false;
        }

        /// <summary>
        /// Analiza transiciones entre turnos para detectar inconsistencias
        /// </summary>
        private static SequenceAnalysisResult AnalyzeShiftTransition(
            DateTime prevTime, 
            DateTime currentTime, 
            EventType prevEvent, 
            EventType currentEvent,
            List<WorkingHourDetail> allSchedules)
        {
            // Ejemplo: CheckOut a las 21:40 seguido de CheckIn a las 05:15
            // Esto podría indicar que 21:40 debería ser CheckIn nocturno, no CheckOut diurno
            
            if (prevEvent == EventType.CheckOut && currentEvent == EventType.CheckIn)
            {
                // Si el CheckOut fue muy tarde (después de 20:00) y el CheckIn muy temprano (antes de 08:00)
                if (prevTime.Hour >= 20 && currentTime.Hour <= 8)
                {
                    // Buscar si hay un turno nocturno que conecte estos eventos
                    var nightSchedule = FindBestNightShiftForSequence(prevTime, currentTime, allSchedules);
                    if (nightSchedule != null)
                    {
                        return new SequenceAnalysisResult
                        {
                            RequiresCorrection = true,
                            SuggestedPreviousEventType = EventType.CheckIn,
                            SuggestedPreviousScheduleId = nightSchedule.WorkingHourDetailId,
                            CorrectionReason = $"Transición sospechosa: CheckOut {prevTime:HH:mm} → CheckIn {currentTime:HH:mm}. " +
                                             $"Parece un turno nocturno completo."
                        };
                    }
                }
            }
            
            return new SequenceAnalysisResult { RequiresCorrection = false };
        }
        /// </summary>
        private (EventType eventType, float confidence) ApplyBusinessLogic(
            EventType originalPrediction, 
            float originalConfidence, 
            DateTime timestamp, 
            WorkingHourDetail detail, 
            PrevEventContext? prev)
        {
            var hour = timestamp.Hour;
            var minute = timestamp.Minute;
            var totalMinutes = hour * 60 + minute;
            
            // Convertir horarios del detail a minutos para comparación fácil
            var checkInMinutes = (int)(detail.CheckInHour * 60);
            var checkOutMinutes = (int)(detail.CheckOutHour * 60);
            
            // Ajustar CheckOut para cruces de medianoche
            if (checkOutMinutes < checkInMinutes)
                checkOutMinutes += 24 * 60; // Agregar 24 horas
            
            // Ajustar timestamp para cruces de medianoche también
            var adjustedTotalMinutes = totalMinutes;
            if (totalMinutes < checkInMinutes && checkOutMinutes > 24 * 60)
                adjustedTotalMinutes += 24 * 60;

            Console.WriteLine($"🧠 BUSINESS LOGIC: Hora={hour:D2}:{minute:D2}, CheckIn={detail.CheckInHour:F1}, CheckOut={detail.CheckOutHour:F1}");
            Console.WriteLine($"🧠 Original: {originalPrediction} (conf: {originalConfidence:F2})");

            // REGLA 1: Sin contexto previo, cerca del inicio del turno → CheckIn
            if (prev == null)
            {
                var distanceFromStart = Math.Abs(adjustedTotalMinutes - checkInMinutes);
                var distanceFromEnd = Math.Abs(adjustedTotalMinutes - checkOutMinutes);
                
                // Si está más cerca del inicio (con margen de 30 min) → CheckIn
                if (distanceFromStart <= 30 && distanceFromStart < distanceFromEnd)
                {
                    Console.WriteLine($"🧠 CORRECCIÓN: Cerca del inicio del turno ({distanceFromStart} min) → CheckIn");
                    return (EventType.CheckIn, Math.Max(originalConfidence, 0.85f));
                }
                
                // Si está más cerca del final (con margen de 30 min) → CheckOut
                if (distanceFromEnd <= 30 && distanceFromEnd < distanceFromStart)
                {
                    Console.WriteLine($"🧠 CORRECCIÓN: Cerca del final del turno ({distanceFromEnd} min) → CheckOut");
                    return (EventType.CheckOut, Math.Max(originalConfidence, 0.85f));
                }
            }

            // REGLA 2: Con contexto previo, aplicar secuencia lógica
            if (prev != null && prev.EventType.HasValue)
            {
                switch (prev.EventType.Value)
                {
                    case EventType.CheckIn:
                        // Después de CheckIn, debe ser LunchOut o CheckOut
                        if (originalPrediction == EventType.CheckIn)
                        {
                            // Decidir entre LunchOut o CheckOut basado en la hora
                            var workDuration = adjustedTotalMinutes - checkInMinutes;
                            if (workDuration > 120 && workDuration < 300) // 2-5 horas de trabajo
                            {
                                Console.WriteLine($"🧠 CORRECCIÓN: Después de CheckIn + duración media → LunchOut");
                                return (EventType.LunchOut, Math.Max(originalConfidence, 0.80f));
                            }
                            else if (workDuration >= 300) // Más de 5 horas
                            {
                                Console.WriteLine($"🧠 CORRECCIÓN: Después de CheckIn + duración larga → CheckOut");
                                return (EventType.CheckOut, Math.Max(originalConfidence, 0.80f));
                            }
                        }
                        break;
                        
                    case EventType.LunchOut:
                        // Después de LunchOut, debe ser LunchIn
                        if (originalPrediction != EventType.LunchIn)
                        {
                            Console.WriteLine($"🧠 CORRECCIÓN: Después de LunchOut → LunchIn");
                            return (EventType.LunchIn, Math.Max(originalConfidence, 0.85f));
                        }
                        break;
                        
                    case EventType.LunchIn:
                        // Después de LunchIn, debe ser CheckOut
                        if (originalPrediction != EventType.CheckOut)
                        {
                            Console.WriteLine($"🧠 CORRECCIÓN: Después de LunchIn → CheckOut");
                            return (EventType.CheckOut, Math.Max(originalConfidence, 0.85f));
                        }
                        break;
                        
                    case EventType.CheckOut:
                        // Después de CheckOut, debe ser CheckIn (nuevo día)
                        if (originalPrediction != EventType.CheckIn)
                        {
                            Console.WriteLine($"🧠 CORRECCIÓN: Después de CheckOut → CheckIn (nuevo turno)");
                            return (EventType.CheckIn, Math.Max(originalConfidence, 0.85f));
                        }
                        break;
                }
            }

            // REGLA 3: Corrección específica para casos problemáticos identificados
            
            // Caso: Horarios diurnos temprano (06:00-08:00) → debería ser CheckIn
            if (hour >= 6 && hour <= 8 && originalPrediction == EventType.CheckOut)
            {
                Console.WriteLine($"🧠 CORRECCIÓN: Hora matutina ({hour:D2}:xx) → CheckIn");
                return (EventType.CheckIn, Math.Max(originalConfidence, 0.80f));
            }
            
            // Caso: Horarios vespertinos inicio (14:00-15:00) → debería ser CheckIn 
            if (hour >= 14 && hour <= 15 && originalPrediction == EventType.CheckOut && prev == null)
            {
                Console.WriteLine($"🧠 CORRECCIÓN: Hora vespertina inicial ({hour:D2}:xx) → CheckIn");
                return (EventType.CheckIn, Math.Max(originalConfidence, 0.80f));
            }
            
            // Caso: Horarios de salida nocturnos (21:00-23:59, 00:00-05:00) → CheckOut
            if (((hour >= 21 && hour <= 23) || (hour >= 0 && hour <= 5)) && 
                originalPrediction == EventType.CheckIn && prev != null)
            {
                Console.WriteLine($"🧠 CORRECCIÓN: Hora nocturna tardía ({hour:D2}:xx) → CheckOut");
                return (EventType.CheckOut, Math.Max(originalConfidence, 0.80f));
            }

            Console.WriteLine($"🧠 SIN CAMBIOS: Manteniendo predicción original");
            return (originalPrediction, originalConfidence);
        }

        private static bool IsNightHourEvent(DateTime timestamp)
        {
            var hour = timestamp.Hour;
            // Considerar nocturno: 20:00-6:00
            return hour >= 20 || hour <= 6;
        }

        private static bool IsDayHourEvent(DateTime timestamp)
        {
            var hour = timestamp.Hour;
            // Considerar diurno: 7:00-19:00
            return hour >= 7 && hour <= 19;
        }
    }
}

public interface IWorkingHoursRepository
{
    Task<List<WorkingHourDetail>> GetDetailsByDynamicScheduleAsync(int dynamicScheduleId);
}