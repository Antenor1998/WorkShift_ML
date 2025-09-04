using Microsoft.ML;
using WorkShiftML.Features;

namespace WorkShiftML.Training;

public static class Trainer {
    public static ITransformer Train(string csvPath, string? modelOutPath = null) {
        var ml = new MLContext(seed: 42);

        Console.WriteLine("📚 Cargando datos de entrenamiento...");
        
        // Carga CSV usando la clase específica para ML.NET
        var data = ml.Data.LoadFromTextFile<AttendanceEventRowML>(
            path: csvPath,
            hasHeader: true,
            separatorChar: ',');

        // Crear enumerable para poder contar registros y analizar distribución
        var dataEnumerable = ml.Data.CreateEnumerable<AttendanceEventRowML>(data, reuseRowObject: false);
        var dataList = dataEnumerable.ToList();
        
        Console.WriteLine($"📊 Datos cargados: {dataList.Count} registros");

        // Mostrar distribución de clases
        var labelCounts = dataList.GroupBy(x => x.Label)
            .ToDictionary(g => g.Key, g => g.Count());
        
        Console.WriteLine("📈 Distribución de clases:");
        foreach (var kvp in labelCounts.OrderBy(x => x.Key))
        {
            Console.WriteLine($"   {kvp.Key}: {kvp.Value} ({kvp.Value * 100.0 / dataList.Count:F1}%)");
        }

        // Split datos en entrenamiento y prueba
        Console.WriteLine("🔄 Dividiendo datos (80% entrenamiento, 20% prueba)...");
        var trainTestSplit = ml.Data.TrainTestSplit(data, testFraction: 0.2, seed: 42);

        Console.WriteLine("🏗️ Construyendo pipeline de ML...");
        var pipeline = ml.Transforms.Conversion.MapValueToKey("Label")
            .Append(ml.Transforms.Concatenate("Features",
                nameof(AttendanceEventRowML.Dow),
                nameof(AttendanceEventRowML.Hour),
                nameof(AttendanceEventRowML.HourSin),
                nameof(AttendanceEventRowML.HourCos),
                nameof(AttendanceEventRowML.IsWeekend),
                nameof(AttendanceEventRowML.InsideWorkWindow),
                nameof(AttendanceEventRowML.DeltaStartMin),
                nameof(AttendanceEventRowML.DeltaEndMin),
                nameof(AttendanceEventRowML.NearLunchInMin),
                nameof(AttendanceEventRowML.NearLunchOutMin),
                nameof(AttendanceEventRowML.MinutesSincePrev),
                nameof(AttendanceEventRowML.Prev_CheckIn),
                nameof(AttendanceEventRowML.Prev_CheckOut),
                nameof(AttendanceEventRowML.Prev_LunchIn),
                nameof(AttendanceEventRowML.Prev_LunchOut)
            ))
            // Algoritmo confiable que funciona en todas las plataformas
            .Append(ml.MulticlassClassification.Trainers.SdcaMaximumEntropy(
                labelColumnName: "Label", 
                featureColumnName: "Features",
                maximumNumberOfIterations: 1000))
            .Append(ml.Transforms.Conversion.MapKeyToValue("PredictedLabel"));

        Console.WriteLine("🎯 Entrenando modelo...");
        var model = pipeline.Fit(trainTestSplit.TrainSet);

        Console.WriteLine("📋 Evaluando modelo en datos de prueba...");
        var predictions = model.Transform(trainTestSplit.TestSet);
        var metrics = ml.MulticlassClassification.Evaluate(predictions, labelColumnName: "Label");

        Console.WriteLine("📊 Métricas del modelo:");
        Console.WriteLine($"   🎯 Precisión Micro: {metrics.MicroAccuracy:F4} ({metrics.MicroAccuracy * 100:F2}%)");
        Console.WriteLine($"   🎯 Precisión Macro: {metrics.MacroAccuracy:F4} ({metrics.MacroAccuracy * 100:F2}%)");
        Console.WriteLine($"   📉 Log Loss: {metrics.LogLoss:F4}");
        Console.WriteLine($"   📉 Log Loss Reducción: {metrics.LogLossReduction:F4}");

        // Mostrar matriz de confusión
        Console.WriteLine("🔍 Matriz de Confusión:");
        var confusionMatrix = metrics.ConfusionMatrix;
        Console.WriteLine(confusionMatrix.GetFormattedConfusionTable());

        if (!string.IsNullOrWhiteSpace(modelOutPath))
        {
            Console.WriteLine($"💾 Guardando modelo en: {modelOutPath}");
            ml.Model.Save(model, trainTestSplit.TrainSet.Schema, modelOutPath);
            Console.WriteLine("✅ Modelo guardado exitosamente!");
        }

        return model;
    }
}