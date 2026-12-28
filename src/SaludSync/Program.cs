using MotorTurnos;
using SaludSync;

if (Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") == Environments.Development) Entorno.CargarArchivo();

var builder = WebApplication.CreateBuilder(args);
var produccion = builder.Environment.IsProduction();

// Alcanza para cualquier pedido menos la foto de una orden, que tiene su propio límite.
builder.WebHost.ConfigureKestrel(k =>
{
    k.Limits.MaxRequestBodySize = 20_000;
    k.AddServerHeader = false;
});
builder.Services.ConfigureHttpJsonOptions(o => Json.Configurar(o.SerializerOptions));
// Un cuerpo mal formado llega a Proteccion.Errores en lugar de contestarse vacío.
builder.Services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);

builder.Services.AddSingleton(s => Entorno.CrearContexto(s.GetRequiredService<IConfiguration>(), produccion, s.GetRequiredService<ILogger<Motor>>()));
builder.Services.AddSingleton(s => Entorno.CrearModelos(s.GetRequiredService<IConfiguration>()));
builder.Services.AddSingleton<Motor>();
builder.Services.AddSingleton<Demo>();
builder.Services.AddSingleton<Ordenes>();
builder.Services.AddSingleton<Panel>();
builder.Services.AddSingleton<Preparacion>();
builder.Services.AddHostedService<TareaDiaria>();

var app = builder.Build();

if (produccion) app.UseHsts();
app.Use(Proteccion.Cabeceras);
app.UseDefaultFiles();
app.UseStaticFiles();
app.Use(Proteccion.Registrar);
app.Use(Proteccion.Errores);
app.Use(Proteccion.Origen);
app.Use(Proteccion.Preparar);
app.UseRouting();
app.Use(Acceso.ControlarAsync);

Rutas.Mapear(app);
// La web resuelve sus propias direcciones, como /oferta/...
app.MapFallbackToFile("index.html").WithMetadata(new Publico());

app.Run();
