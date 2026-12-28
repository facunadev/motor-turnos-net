// Mide el modelo configurado en .env, con la base de docker-compose.yml.
//   dotnet run --project evaluacion -- ordenes       lee las 25 órdenes inventadas
//   dotnet run --project evaluacion -- ordenes 3     solo las primeras 3, para probar un equipo lento
//   dotnet run --project evaluacion -- rag           compara las búsquedas del RAG
using Evaluacion;
using Microsoft.Extensions.Configuration;
using MotorTurnos;
using SaludSync;

Entorno.CargarArchivo();
var entorno = new ConfigurationBuilder().AddEnvironmentVariables().Build();
await using var db = Entorno.CrearBase(entorno, produccion: false);
await db.EjecutarAsync(Motor.Esquema);
// Con otro identificador, las mediciones no se mezclan con el uso del sitio.
var motor = new Motor(new()
{
    Config = Negocio.Config with { Id = $"evaluacion-{Guid.NewGuid():N}" },
    Db = db,
    Secreto = "evaluacion",
    UrlBase = "",
});
var modelos = Entorno.CrearModelos(entorno);

switch (args)
{
    case ["ordenes"]:
        return await LecturaDeOrdenes.MedirAsync(motor, modelos, entorno, int.MaxValue);
    case ["ordenes", var n] when int.TryParse(n, out var cantidad) && cantidad > 0:
        return await LecturaDeOrdenes.MedirAsync(motor, modelos, entorno, cantidad);
    case ["rag"]:
        return await BusquedaRag.MedirAsync(motor, modelos);
    default:
        Console.Error.WriteLine("Uso: dotnet run --project evaluacion -- ordenes [cantidad] | rag");
        return 1;
}
