using LogInsight.Data;
using LogInsight.Repositories;
using LogInsight.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;
using System.Reflection;

var builder = WebApplication.CreateBuilder(args);

if (builder.Environment.IsDevelopment())
{
    builder.Configuration.AddUserSecrets<Program>();
}

const string FrontendCorsPolicy = "FrontendCorsPolicy";

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddCors(options =>
{
    options.AddPolicy(FrontendCorsPolicy, policy =>
    {
        policy.WithOrigins(
                "http://localhost:5173",
                "http://127.0.0.1:5173",
                "http://localhost:4173",
                "http://127.0.0.1:4173")
            .AllowAnyHeader()
            .AllowAnyMethod()
            .WithExposedHeaders(
                "Content-Disposition",
                "X-Csv-Row-Count",
                "X-Csv-Unknown-Organizations",
                "X-Csv-Unknown-Organization-Percentage",
                "X-Csv-Detail-Candidates",
                "X-Csv-Detail-Attempts",
                "X-Csv-Detail-Succeeded",
                "X-Csv-Detail-Timeouts",
                "X-Csv-Detail-Failed");
    });
});

builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "LogInsight Chile API",
        Version = "v1",
        Description = "Mini data pipeline: ingesta desde MercadoPublico, almacenamiento en PostgreSQL y metricas agregadas."
    });

    var xmlFilename = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
    var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFilename);

    if (File.Exists(xmlPath))
    {
        options.IncludeXmlComments(xmlPath, includeControllerXmlComments: true);
    }
});

builder.Services.AddDbContext<AppDbContext>(options =>
{
    options.UseNpgsql(builder.Configuration.GetConnectionString("Postgres"));
});

builder.Services.Configure<MercadoPublicoApiOptions>(
    builder.Configuration.GetSection(MercadoPublicoApiOptions.SectionName));

builder.Services.AddHttpClient<IMercadoPublicoClient, MercadoPublicoClient>((serviceProvider, httpClient) =>
{
    var options = serviceProvider
        .GetRequiredService<Microsoft.Extensions.Options.IOptions<MercadoPublicoApiOptions>>()
        .Value;

    httpClient.BaseAddress = new Uri(options.BaseUrl);
    httpClient.Timeout = TimeSpan.FromSeconds(120);
});

builder.Services.AddScoped<ITenderIngestionService, TenderIngestionService>();
builder.Services.AddScoped<ITenderCsvService, TenderCsvService>();
builder.Services.AddScoped<ITenderRepository, TenderRepository>();
builder.Services.AddScoped<IMetricsRepository, MetricsRepository>();
builder.Services.AddSingleton<ExportJobStore>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseCors(FrontendCorsPolicy);
app.MapControllers();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<LogInsight.Data.AppDbContext>();
    db.Database.Migrate();
}

app.Run();

public partial class Program;
