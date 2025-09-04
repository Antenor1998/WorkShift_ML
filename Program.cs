using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.ML;
using WorkShiftML.Inference;
using WorkShiftML.Training;
using WorkShiftML.Infrastructure;
using WorkShiftML.Commands;

// Si se pasa argumento "train", ejecuta entrenamiento
if (args.Length > 0 && args[0] == "train")
{
    await TrainingCommand.GenerateAndTrainAsync();
    return;
}

// Si se pasa argumento "test", ejecuta pruebas del modelo
if (args.Length > 0 && args[0] == "test")
{
    await WorkShiftML.TestModel.RunTestsAsync();
    return;
}

// Si no, ejecuta la web API normal
var builder = WebApplication.CreateBuilder(args);

// Registro del repositorio usando CSV
var csvPath = Path.Combine(AppContext.BaseDirectory, "Data", "WorkingHours.csv");
builder.Services.AddSingleton<IWorkingHoursRepository>(sp => new CsvWorkingHoursRepository(csvPath));


builder.Services.AddSingleton(sp => {
    var modelPath = Path.Combine(AppContext.BaseDirectory, "models", "attendance_model.zip");
    ITransformer model;
    if (File.Exists(modelPath)) {
        var ml = new MLContext();
        using var fs = File.OpenRead(modelPath);
        model = ml.Model.Load(fs, out _);
    }
    else {
        // Entrena desde tu CSV de features (sintético o real)
        var csv = Path.Combine(AppContext.BaseDirectory, "data", "features.csv");
        Directory.CreateDirectory(Path.GetDirectoryName(modelPath)!);
        model = Trainer.Train(csv, modelPath);
    }
    return new AttendanceClassifier(model);
});




builder.Services.AddScoped<AttendanceService>();

// Agregar controladores con configuración JSON case-insensitive
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNameCaseInsensitive = true;
    });

var app = builder.Build();

// Configurar puerto 5000 como predeterminado
app.Urls.Add("http://localhost:5000");

app.MapControllers();
app.Run();