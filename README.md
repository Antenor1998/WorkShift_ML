# 🤖 WorkShiftML - Sistema Inteligente de Clasificación de Asistencia

[![.NET 8.0](https://img.shields.io/badge/.NET-8.0-purple)](https://dotnet.microsoft.com/en-us/download/dotnet/8.0)
[![ML.NET](https://img.shields.io/badge/ML.NET-3.0-blue)](https://dotnet.microsoft.com/apps/machinelearning-ai/ml-dotnet)
[![License](https://img.shields.io/badge/License-MIT-green)](LICENSE)

## 📖 Descripción

**WorkShiftML** es un sistema avanzado de machine learning desarrollado en C# con .NET 8.0 que utiliza inteligencia artificial para clasificar automáticamente eventos de asistencia laboral. El sistema puede predecir si un timestamp corresponde a una entrada (`CheckIn`), salida (`CheckOut`), salida a almuerzo (`LunchOut`) o regreso de almuerzo (`LunchIn`).

### 🎯 Características Principales

- **🧠 Machine Learning Avanzado**: Utiliza ML.NET con algoritmo SDCA para clasificación multiclase
- **🔄 Corrección Retrospectiva**: Sistema inteligente que detecta y sugiere correcciones en secuencias de eventos
- **🌙 Soporte para Turnos Nocturnos**: Manejo especializado de horarios que cruzan medianoche
- **📊 Alta Precisión**: Alcanza 93.92% de precisión en clasificación
- **🎛️ Lógica de Negocio Inteligente**: Reglas contextuales que mejoran las predicciones
- **🔍 Análisis de Consistencia Temporal**: Detecta patrones sospechosos entre eventos consecutivos

## 🏗️ Arquitectura del Sistema

### 📁 Estructura del Proyecto

```
WorkShiftML/
├── 📂 Controllers/          # API REST controllers
├── 📂 Domain/              # Modelos de dominio
├── 📂 Features/            # Ingeniería de características ML
├── 📂 Inference/           # Motor de inferencia y clasificación
├── 📂 Training/            # Entrenamiento del modelo
├── 📂 Infrastructure/      # Acceso a datos
├── 📂 Evaluation/          # Evaluación de modelos
├── 📂 Data/               # Datos de entrenamiento
└── 📂 Enums/              # Enumeraciones
```

### 🧩 Componentes Clave

#### 1. **AttendanceService** 🎯
**Archivo**: `Inference/AttendanceService.cs`

Es el corazón del sistema de inferencia, responsable de:

- **Selección Inteligente de Horarios**: Utiliza algoritmos contextuales para elegir el horario más probable
- **Corrección de Predicciones**: Aplica lógica de negocio para corregir predicciones incorrectas del modelo ML
- **Análisis de Secuencias**: Detecta inconsistencias temporales entre eventos consecutivos
- **Manejo de Turnos Nocturnos**: Lógica especializada para horarios que cruzan medianoche

**Algoritmos implementados**:
```csharp
// Umbrales adaptativos por tipo de turno
private const double NightShiftAssignThreshold = 1500.0;    // Turnos nocturnos
private const double AfternoonShiftAssignThreshold = 300.0; // Turnos vespertinos
private const double AssignThreshold = 200.0;              // Turnos diurnos
```

#### 2. **AttendanceClassifier** 🤖
**Archivo**: `Inference/AttendanceClassifier.cs`

Wrapper del modelo ML.NET que proporciona:

- **Predicción de Eventos**: Clasificación multiclase con confianza
- **Scoring de Horarios**: Algoritmo de puntuación para selección de horarios
- **Detección de Turnos Nocturnos**: Lógica especializada para identificar horarios nocturnos

**Algoritmo de Scoring**:
```csharp
public static double ScoreDetailSelection(EventType predictedType, DateTime t, WorkingHourDetail d)
{
    // Calcula distancia temporal a eventos esperados
    var dist = Math.Abs((t - expected).TotalMinutes);
    var penalty = inside ? 0 : 60; // Penalización por estar fuera de ventana
    
    // Bonificación para turnos nocturnos
    if (IsNightShift(d) && IsNightTime(t))
        penalty = penalty / 2;
    
    return dist + penalty;
}
```

#### 3. **FeatureBuilder** 🔧
**Archivo**: `Features/FeatureBuilder.cs`

Sistema de ingeniería de características que convierte datos temporales en features ML:

**Características Temporales**:
- **Características Circulares**: `sin/cos` para representar la naturaleza cíclica del tiempo
- **Día de la Semana**: Normalizado para contexto laboral
- **Ventanas de Trabajo**: Detección si el timestamp está dentro del horario laboral
- **Distancias Temporales**: Minutos desde inicio/fin de turno y eventos de almuerzo

**Características Contextuales**:
- **Eventos Previos**: One-hot encoding del último evento registrado
- **Tiempo Transcurrido**: Minutos desde el evento anterior
- **Fin de Semana**: Indicador booleano

```csharp
public static (double hour, double sin, double cos) CircularHour(DateTime t)
{
    var h = t.Hour + t.Minute / 60.0;
    var angle = 2 * Math.PI * h / 24.0;
    return (h, Math.Sin(angle), Math.Cos(angle));
}
```

#### 4. **Trainer** 🎓
**Archivo**: `Training/Trainer.cs`

Motor de entrenamiento que implementa:

**Algoritmo ML**: **SDCA (Stochastic Dual Coordinate Ascent)**
- **Tipo**: Clasificación multiclase con máxima entropía
- **Ventajas**: Rápido, escalable, funciona en todas las plataformas
- **Configuración**: 1000 iteraciones máximas

**Pipeline de Entrenamiento**:
```csharp
var pipeline = ml.Transforms.Conversion.MapValueToKey("Label")
    .Append(ml.Transforms.Concatenate("Features", [características]))
    .Append(ml.MulticlassClassification.Trainers.SdcaMaximumEntropy(
        labelColumnName: "Label", 
        featureColumnName: "Features",
        maximumNumberOfIterations: 1000))
    .Append(ml.Transforms.Conversion.MapKeyToValue("PredictedLabel"));
```

**Métricas de Evaluación**:
- Precisión Micro/Macro
- Log Loss y reducción
- Matriz de confusión completa
- División 80/20 entrenamiento/prueba

#### 5. **SyntheticDataGenerator** 🎲
**Archivo**: `Training/SyntheticDataGenerator.cs`

Generador de datos sintéticos realistas que:

**Tipos de Horarios**:
- **Type = 0 (Trabajo)**: Genera `CheckIn` + `CheckOut`
- **Type = 1 (Comida)**: Genera `LunchOut` + `LunchIn`

**Variaciones Realistas**:
```csharp
// Variación temporal por tipo de evento
EventType.CheckIn => 15 min,     // ±15 min para entradas
EventType.CheckOut => 25 min,    // ±25 min para salidas
EventType.LunchOut => 10 min,    // ±10 min para almuerzo
EventType.LunchIn => 10 min      // ±10 min para almuerzo
```

**Características Avanzadas**:
- Simulación de ausentismo (5%)
- Manejo de cruces de medianoche
- Secuencias temporales coherentes
- Contexto entre eventos consecutivos

## 🧠 Algoritmos Inteligentes Implementados

### 1. **Algoritmo de Selección de Horarios** 🎯

**Método**: `PickProvisionalDetail`

Implementa lógica jerárquica de selección:

```csharp
// NIVEL 1: Filtrado de horarios válidos
var validCandidates = candidates.Where(d => !(d.CheckInHour == 0m && d.CheckOutHour == 0m));

// NIVEL 2: Clasificación por tipo de hora
if (currentHour >= 5 && currentHour <= 9) {
    // Zona crítica madrugada - evaluar contexto previo
    if (prev?.TimestampLocal.HasValue == true) {
        if (IsNightHourEvent(prev.TimestampLocal.Value)) {
            // Priorizar turnos nocturnos por contexto
        }
    }
}

// NIVEL 3: Selección por distancia mínima
var bestDistance = CalculateMinDistance(timestamp, schedule);
```

### 2. **Algoritmo de Corrección Retrospectiva** 🔄

**Método**: `AnalyzeSequenceConsistency`

Detecta patrones inconsistentes y sugiere correcciones:

```csharp
// Detección de turno nocturno completo
if (prevEvent == EventType.CheckOut && timeDiff.TotalHours >= 6 && timeDiff.TotalHours <= 12) {
    var nightSchedule = FindBestNightShiftForSequence(prevTime, currentTime, allSchedules);
    if (nightSchedule != null) {
        return new SequenceAnalysisResult {
            RequiresCorrection = true,
            SuggestedPreviousEventType = EventType.CheckIn,
            SuggestedCurrentEventType = EventType.CheckOut,
            SuggestedPreviousScheduleId = nightSchedule.WorkingHourDetailId
        };
    }
}
```

### 3. **Algoritmo de Lógica de Negocio** 🧠

**Método**: `ApplyBusinessLogic`

Sistema de reglas contextuales:

```csharp
// REGLA 1: Sin contexto previo, cerca del inicio → CheckIn
if (prev == null && distanceFromStart <= 30 && distanceFromStart < distanceFromEnd) {
    return (EventType.CheckIn, Math.Max(originalConfidence, 0.85f));
}

// REGLA 2: Secuencia lógica de eventos
switch (prev.EventType.Value) {
    case EventType.CheckIn:
        // Después de CheckIn → LunchOut o CheckOut según duración
        break;
    case EventType.LunchOut:
        // Después de LunchOut → siempre LunchIn
        break;
}

// REGLA 3: Correcciones por franja horaria
if (hour >= 6 && hour <= 8 && originalPrediction == EventType.CheckOut) {
    return (EventType.CheckIn, Math.Max(originalConfidence, 0.80f));
}
```

### 4. **Algoritmo de Búsqueda de Horarios Nocturnos** 🌙

**Método**: `FindBestNightShiftForSequence`

Optimiza la selección de horarios para secuencias nocturnas:

```csharp
foreach (var schedule in nightShifts) {
    var checkInDistance = Math.Abs((checkInTime - scheduleCheckIn).TotalMinutes);
    var checkOutDistance = Math.Abs((checkOutTime - scheduleCheckOut).TotalMinutes);
    
    // Score combinado priorizando ambos eventos cercanos
    var combinedScore = checkInDistance + checkOutDistance;
    
    // Verificar tolerancia (90 minutos por evento)
    if (checkInDistance <= 90 && checkOutDistance <= 90) {
        if (combinedScore < bestScore) {
            bestScore = combinedScore;
            bestMatch = schedule;
        }
    }
}
```

## 📊 Features de Machine Learning

### Características Temporales
| Feature | Descripción | Algoritmo |
|---------|-------------|-----------|
| `Hour` | Hora decimal (14.5 = 14:30) | Extracción directa |
| `HourSin/HourCos` | Representación circular de la hora | `sin/cos(2π * hour/24)` |
| `Dow` | Día de la semana | Mapeo `.NET DayOfWeek` |
| `IsWeekend` | Indicador fin de semana | Booleano Sáb/Dom |

### Características Contextuales
| Feature | Descripción | Cálculo |
|---------|-------------|---------|
| `InsideWorkWindow` | Dentro de ventana laboral | `start-120min ≤ t ≤ end+120min` |
| `DeltaStartMin` | Minutos desde inicio turno | `abs(t - checkIn)` |
| `DeltaEndMin` | Minutos hasta fin turno | `abs(t - checkOut)` |
| `NearLunchOutMin` | Proximidad a salida almuerzo | Distancia temporal |
| `NearLunchInMin` | Proximidad a regreso almuerzo | Distancia temporal |

### Características de Secuencia
| Feature | Descripción | Encoding |
|---------|-------------|----------|
| `MinutesSincePrev` | Tiempo desde evento anterior | Minutos transcurridos |
| `Prev_CheckIn` | Evento previo fue CheckIn | One-hot (0/1) |
| `Prev_CheckOut` | Evento previo fue CheckOut | One-hot (0/1) |
| `Prev_LunchIn` | Evento previo fue LunchIn | One-hot (0/1) |
| `Prev_LunchOut` | Evento previo fue LunchOut | One-hot (0/1) |

## 🚀 Uso del Sistema

### Instalación y Configuración

```bash
# Clonar repositorio
git clone <repo-url>
cd WorkShiftML

# Restaurar dependencias
dotnet restore

# Compilar proyecto
dotnet build
```

### Entrenamiento del Modelo

```bash
# Entrenar modelo con datos sintéticos
dotnet run train

# Salida esperada:
# 📚 Generando datos sintéticos...
# 🎯 Entrenando modelo...
# 📊 Precisión Micro: 93.92%
# 💾 Modelo guardado en: models/attendance_model.zip
```

### Pruebas del Sistema

```bash
# Ejecutar casos de prueba
dotnet run test

# Incluye pruebas de:
# - Turnos diurnos y nocturnos
# - Secuencias de eventos
# - Corrección retrospectiva
# - Casos límite temporales
```

### API REST

El sistema expone una API REST para integración:

```http
POST /api/attendance/classify
Content-Type: application/json

{
    "employeeId": "emp_001",
    "dynamicScheduleId": 8,
    "timestampLocal": "2025-09-04T21:30:00",
    "prevEventTimestamp": "2025-09-04T14:00:00",
    "prevEventType": "CheckIn"
}
```

**Respuesta**:
```json
{
    "success": true,
    "type": "CheckOut",
    "confidence": 95.8,
    "workingHourDetailId": 3363,
    "usedFallback": false,
    "message": null,
    "suggestedCorrection": null
}
```

### Integración en Aplicaciones

```csharp
// Configurar servicios
services.AddSingleton<AttendanceClassifier>();
services.AddScoped<AttendanceService>();
services.AddScoped<IWorkingHoursRepository, CsvWorkingHoursRepository>();

// Usar el servicio
var result = await attendanceService.ClassifyAsync(
    employeeId: "emp_001",
    dynamicScheduleId: 8,
    timestampLocal: DateTime.Now,
    prev: lastEventContext
);

// Verificar si requiere corrección
if (result.SuggestedCorrection != null) {
    Console.WriteLine($"Corrección sugerida: {result.SuggestedCorrection.Reason}");
    // Aplicar lógica de corrección según reglas de negocio
}
```

## 📈 Rendimiento del Sistema

### Métricas del Modelo ML
- **🎯 Precisión**: 93.92%
- **⚡ Velocidad**: < 10ms por predicción
- **💾 Tamaño del Modelo**: ~2MB
- **🔧 Features**: 15 características optimizadas

### Configuración de Umbrales
```csharp
// Umbrales de confianza por contexto
ConfidenceThreshold = 0.55f;                    // Umbral general
NightShiftAssignThreshold = 1500.0;            // Turnos nocturnos (más tolerante)
AfternoonShiftAssignThreshold = 300.0;         // Turnos vespertinos
AssignThreshold = 200.0;                       // Turnos diurnos (más estricto)
```

## 🔧 Configuración Avanzada

### Personalización de Horarios

El sistema lee horarios desde CSV con la estructura:
```csv
WorkingHourDetailId,DynamicScheduleId,Type,DayOfWeekCsv,CheckInHour,CheckOutHour
3363,8,0,4,14.0,21.5
3377,8,0,4,22.0,5.0
```

**Campos importantes**:
- `Type`: 0=Trabajo, 1=Comida
- `DayOfWeekCsv`: 0=Domingo, 1=Lunes, ..., 6=Sábado
- `CheckInHour/CheckOutHour`: Formato decimal (21.5 = 21:30)

### Ajuste de Algoritmos

```csharp
// Personalizar variaciones en datos sintéticos
EventType.CheckIn => 15,      // ±15 min para entradas
EventType.CheckOut => 25,     // ±25 min para salidas

// Ajustar ventanas de tolerancia
var betaMinutes = 120;        // Ventana de trabajo ±2 horas

// Configurar detección nocturna
IsNightShift = d.CheckInHour >= 20m || d.CheckOutHour <= 8m;
```

## 🛠️ Tecnologías Utilizadas

- **Framework**: .NET 8.0
- **ML Framework**: ML.NET 3.0
- **Algoritmo**: SDCA (Stochastic Dual Coordinate Ascent)
- **API**: ASP.NET Core
- **Datos**: CSV, Entity Framework compatible
- **Testing**: xUnit (configuración preparada)

## 📝 Contribuciones

Las contribuciones son bienvenidas. Para cambios importantes:

1. Fork el repositorio
2. Crea una rama feature (`git checkout -b feature/nueva-funcionalidad`)
3. Commit tus cambios (`git commit -am 'Agregar nueva funcionalidad'`)
4. Push a la rama (`git push origin feature/nueva-funcionalidad`)
5. Abre un Pull Request

## 📄 Licencia

Este proyecto está licenciado bajo la Licencia MIT. Ver el archivo `LICENSE` para más detalles.

## 🤝 Soporte

Para soporte o preguntas:
- 📧 Email: [tu-email@ejemplo.com]
- 💬 Issues: [GitHub Issues](https://github.com/tu-usuario/WorkShiftML/issues)
- 📚 Documentación: Ver archivos en `/docs`

---

**WorkShiftML** - Transformando la gestión de asistencia con inteligencia artificial 🚀
