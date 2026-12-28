using Microsoft.AspNetCore.Mvc;
using MotorTurnos;

namespace SaludSync;

public static class Rutas
{
    /// <summary>Todo exige sesión salvo lo marcado como Publico (ver Acceso).</summary>
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").AddEndpointFilter(Proteccion.Validar);
        Publicas(api.MapGroup("").WithMetadata(new Publico()));
        Pacientes(api);
        Ordenes(api);
        Equipo(api.MapGroup("/equipo").WithMetadata(Acceso.Equipo));
        Administracion(api.MapGroup("/admin").WithMetadata(Acceso.Administracion));
        api.MapFallback(() => Results.Json(new { error = "No existe.", codigo = "no_existe" }, statusCode: 404));
    }

    private static readonly object Listo = new { ok = true };

    private static IResult Creado(object datos) => Results.Json(datos, statusCode: 201);

    private static void Publicas(RouteGroupBuilder api)
    {
        api.MapGet("/salud", async (Motor motor) =>
        {
            await motor.Contexto.Db.EjecutarAsync("select 1");
            return Listo;
        });

        api.MapGet("/negocio", async (Motor motor, Demo demo, ModelosIA modelos) =>
        {
            var config = motor.Contexto.Config;
            return new
            {
                config.Nombre,
                config.ZonaHoraria,
                Servicios = config.Servicios.Select(s => new { s.Id, s.Nombre }),
                Asistente = config.Asistente.Nombre,
                config.Reglas.HorasMinimasCancelacion,
                config.Conocimiento,
                IaActiva = modelos.Chat.Proveedor is not null,
                CuentasDemo = await demo.DisponiblesAsync(),
            };
        });

        api.MapPost("/sesion", async (EntradaIngreso d, HttpContext http, Motor motor, IHostEnvironment entorno) =>
        {
            await motor.Limites.ControlarAsync($"ingreso:{http.ClaveIp(motor)}", 20, 60);
            await motor.Limites.ControlarAsync($"ingreso:doc:{d.Documento}", 20, 60);
            var persona = await motor.Personas.IngresarAsync(d.Documento, d.Pin);
            var ctx = motor.Contexto;
            http.Response.Cookies.Append(Sesion.Cookie, Firma.Firmar("sesion", "persona", persona.Id, ctx.Ahora.AddHours(Sesion.Horas), ctx.Secreto), new()
            {
                HttpOnly = true,
                Secure = entorno.IsProduction(),
                SameSite = SameSiteMode.Lax,
                Path = "/",
                MaxAge = TimeSpan.FromHours(Sesion.Horas),
            });
            return persona;
        });
        // Sin sesión contesta null. Se escribe a mano porque ASP.NET dejaría la respuesta vacía.
        api.MapGet("/sesion", async (HttpContext http, Motor motor) => await Acceso.PersonaActualAsync(http, motor) is { } persona
            ? Results.Json(persona)
            : Results.Text("null", "application/json"));
        api.MapDelete("/sesion", (HttpContext http) =>
        {
            http.Response.Cookies.Delete(Sesion.Cookie);
            return Listo;
        });

        // El enlace firmado alcanza como identificación: solo sirve para ese turno y vence.
        api.MapGet("/ofertas/{token}", (string token, Motor motor) => motor.Espera.VerOfertaAsync(token));
        api.MapPost("/ofertas/{token}", async (string token, HttpContext http, Motor motor) =>
        {
            await motor.Limites.ControlarAsync($"oferta:{http.ClaveIp(motor)}", 20, 60);
            return await motor.Espera.AceptarOfertaAsync(token);
        });
    }

    private static void Pacientes(RouteGroupBuilder api)
    {
        api.MapGet("/cupos", (string servicio, string? franja, Motor motor) =>
        {
            // En la dirección la franja viaja como texto ("manana"), igual que en el JSON.
            var f = franja is null ? Franja.Cualquiera : Json.Leer<Franja>(Json.Escribir(franja));
            return motor.Agenda.BuscarAsync(new(servicio, Franja: f));
        });

        api.MapGet("/reservas", (Sesion s, Motor motor) => motor.Reservas.DePersonaAsync(s.Id));
        api.MapPost("/reservas", async (EntradaReserva d, Sesion s, Motor motor) =>
            Creado(await motor.Reservas.ReservarAsync(s.Id, d.CupoId, d.Origen))).WithMetadata(Acceso.Pacientes);
        api.MapPost("/reservas/{id}/cancelar", async (int id, Sesion s, Motor motor) =>
            new { Avisados = await motor.Cancelaciones.CancelarAsync(id, s.Persona.Rol == Rol.Cliente ? s.Id : null) });

        api.MapGet("/espera", (Sesion s, Motor motor) => motor.Espera.DePersonaAsync(s.Id));
        api.MapPost("/espera", async (EntradaEspera d, Sesion s, Motor motor) =>
        {
            await motor.Espera.AnotarseAsync(s.Id, d.ServicioId, d.Franja);
            return Creado(Listo);
        }).WithMetadata(Acceso.Pacientes);
        api.MapDelete("/espera/{id}", async (int id, Sesion s, Motor motor) =>
        {
            await motor.Espera.SalirAsync(s.Id, id);
            return Listo;
        });

        api.MapGet("/mensajes", (Sesion s, Motor motor) => motor.Mensajeria.BandejaAsync(s.Id));
        api.MapPost("/mensajes/leidos", async (Sesion s, Motor motor) =>
        {
            await motor.Mensajeria.MarcarLeidosAsync(s.Id);
            return Listo;
        });

        api.MapGet("/chat", (Sesion s, Motor motor) => motor.Asistente.HistorialAsync(s.Id));
        api.MapPost("/chat", async (EntradaChat d, Sesion s, HttpContext http, Motor motor, ModelosIA modelos) =>
        {
            // Dos límites: el de la persona frena abusos; el de la IP, a quien rota de cuenta.
            await motor.Limites.ControlarAsync($"chat:{s.Id}", 15, 60);
            await motor.Limites.ControlarAsync($"chat:{http.ClaveIp(motor)}", 100, 3600);
            return await motor.Asistente.ConversarAsync(modelos.Chat, s.Persona, d.Texto, d.Consulta);
        }).WithMetadata(Acceso.Pacientes);
        // Es un pedido aparte: con varias copias del servidor o un proxy en el medio, no hay
        // garantía de enterarse cuando el navegador corta la conexión.
        api.MapPost("/chat/detener", async (EntradaDetener d, Sesion s, Motor motor) =>
        {
            await motor.Asistente.DetenerAsync(s.Id, d.Consulta);
            return Listo;
        }).WithMetadata(Acceso.Pacientes);
        api.MapDelete("/chat", async (Sesion s, Motor motor) =>
        {
            await motor.Asistente.ReiniciarAsync(s.Id);
            return Listo;
        });
    }

    private static void Ordenes(RouteGroupBuilder api)
    {
        api.MapGet("/ordenes", (Sesion s, Ordenes ordenes) => ordenes.DePersonaAsync(s.Id));
        api.MapPost("/ordenes", async (EntradaOrden d, Sesion s, HttpContext http, Motor motor, Ordenes ordenes) =>
        {
            await motor.Limites.ControlarAsync($"orden:{s.Id}", 10, 3600);
            await motor.Limites.ControlarAsync($"orden:{http.ClaveIp(motor)}", 20, 3600);
            return Creado(await ordenes.CrearAsync(s.Id, d.Plan, d.Imagen));
        }).WithMetadata(Acceso.Pacientes, new RequestSizeLimitAttribute(SaludSync.Ordenes.MaxImagen * 14L / 10));
        api.MapGet("/ordenes/{id}/imagen", async (int id, Sesion s, HttpContext http, Ordenes ordenes) =>
        {
            var (imagen, tipo) = await ordenes.ImagenAsync(id, s.Persona);
            http.Response.Headers.CacheControl = "private, no-store";
            return Results.Bytes(imagen, tipo);
        });
    }

    private static void Equipo(RouteGroupBuilder api)
    {
        api.MapGet("/agenda", (Panel panel) => panel.AgendaAsync());
        api.MapGet("/espera", (Panel panel) => panel.EsperaAsync());
        api.MapGet("/ia", (Panel panel) => panel.IAAsync());
        api.MapGet("/ordenes", (Ordenes ordenes) => ordenes.PendientesAsync());
        api.MapPost("/ordenes/{id}", async (int id, EntradaResolucion d, Ordenes ordenes) =>
        {
            await ordenes.ResolverAsync(id, d.Aprobar, d.Datos, d.Motivo.Trim());
            return Listo;
        });
    }

    /// <summary>Alta, baja y modificación de usuarios y profesionales.</summary>
    private static void Administracion(RouteGroupBuilder api)
    {
        api.MapGet("/usuarios", async (Motor motor) => (await motor.Administracion.ListarUsuariosAsync())
            .Select(u => new { u.Id, u.Documento, u.Nombre, u.Rol, u.Activa, u.Turnos, Protegida = u.Documento == Demo.DocumentoAdmin }));
        api.MapPost("/usuarios", async (EntradaUsuario d, Sesion s, Motor motor) =>
        {
            await LimitarAltasAsync(motor, s);
            return Creado(await motor.Personas.CrearAsync(new(d.Documento, d.Nombre.Trim(), d.Pin, d.Rol)));
        });
        api.MapPatch("/usuarios/{id}", async (int id, EntradaCambiosUsuario d, Motor motor) =>
        {
            if ((d.Pin is not null || d.Rol != Rol.Admin) && await EsAdminInicialAsync(motor, id))
            {
                throw new ErrorTurnos("cuenta_protegida", "Es la cuenta que garantiza el acceso a Administración: solo se puede cambiar el nombre.", 403);
            }
            await motor.Administracion.EditarUsuarioAsync(id, d.Nombre.Trim(), d.Rol, d.Pin);
            return Listo;
        });
        api.MapPost("/usuarios/{id}/baja", async (int id, EntradaBaja d, Sesion s, Motor motor) =>
        {
            // Siempre tiene que quedar una cuenta que pueda administrar.
            if (await EsAdminInicialAsync(motor, id))
            {
                throw new ErrorTurnos("cuenta_protegida", "Es la cuenta que garantiza el acceso a Administración: no se puede dar de baja.", 403);
            }
            if (id == s.Id) throw new ErrorTurnos("baja_propia", "No podés dar de baja tu propia cuenta.", 400);
            return new { Suspendidos = await motor.Administracion.DesactivarUsuarioAsync(id, d.Confirmar) };
        });
        api.MapPost("/usuarios/{id}/reactivar", async (int id, Motor motor) =>
            new { Recuperados = await motor.Administracion.ReactivarUsuarioAsync(id) });

        api.MapGet("/profesionales", (Motor motor) => motor.Administracion.ListarRecursosAsync());
        api.MapPost("/profesionales", async (EntradaProfesional d, Sesion s, Motor motor) =>
        {
            await LimitarAltasAsync(motor, s);
            return Creado(new { Id = await motor.Administracion.CrearRecursoAsync(d.Nombre.Trim(), d.ServicioId, d.Lugar.Trim(), d.Agenda) });
        });
        api.MapPatch("/profesionales/{id}", async (string id, EntradaCambiosProfesional d, Motor motor) =>
        {
            await motor.Administracion.EditarRecursoAsync(id, d.Nombre.Trim(), d.Lugar.Trim());
            return Listo;
        });
        api.MapPost("/profesionales/{id}/baja", async (string id, EntradaBaja d, Motor motor) =>
            new { Suspendidos = await motor.Administracion.DesactivarRecursoAsync(id, d.Confirmar) });
        api.MapPost("/profesionales/{id}/reactivar", async (string id, Motor motor) =>
            new { Recuperados = await motor.Administracion.ReactivarRecursoAsync(id) });

        static Task LimitarAltasAsync(Motor motor, Sesion s) => motor.Limites.ControlarAsync($"altas:{s.Id}", 30, 3600);
        static async Task<bool> EsAdminInicialAsync(Motor motor, int id) =>
            (await motor.Administracion.ListarUsuariosAsync()).Any(u => u.Id == id && u.Documento == Demo.DocumentoAdmin);
    }
}
