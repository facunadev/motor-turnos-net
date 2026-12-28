using System.Text.Json;
using System.Text.Json.Nodes;

namespace SaludSync.Pruebas;

public class ApiPruebas
{
    [Fact]
    public async Task SinSesionOConUnaSesionAlteradaNoSeAccedeANada()
    {
        await using var s = await Sitio.CrearAsync();
        (await s.Pedir("GET", "/reservas")).Es(401, "sin_sesion");
        (await s.Pedir("GET", "/cualquier-ruta")).Es(401, "sin_sesion"); // lo que no se marcó como público también pide sesión
        Assert.Equal("application/json", (await s.Pedir("GET", "/sesion")).Tipo); // null, pero no vacío: la web lo necesita para mostrar el ingreso
        var cookie = await s.Marta();
        Assert.Equal("Marta Benítez", (string?)(await s.Pedir("GET", "/sesion", cookie)).Datos!["nombre"]);
        (await s.Pedir("GET", "/reservas", cookie)).Es(200);
        (await s.Pedir("GET", "/reservas", $"{cookie}x")).Es(401, "sin_sesion");
        (await s.Pedir("GET", "/cualquier-ruta", cookie)).Es(404, "no_existe");
        (await s.Pedir("POST", "/sesion", cuerpo: new { documento = "10000001", pin = "0000" })).Es(401, "ingreso_invalido");
    }

    [Fact]
    public async Task UnPacienteNoEntraAlPanelNiCancelaTurnosAjenosElEquipoSi()
    {
        await using var s = await Sitio.CrearAsync();
        var (marta, julian, equipo) = (await s.Marta(), await s.Julian(), await s.Recepcion());
        (await s.Pedir("GET", "/equipo/agenda", marta)).Es(403, "sin_permiso");
        (await s.Pedir("POST", "/equipo/ordenes/1", marta, "nada")).Es(403, "sin_permiso"); // el rol se controla antes que los datos
        (await s.Pedir("POST", "/reservas", equipo, new { cupoId = 1 })).Es(403, "sin_permiso");

        var cupo = (int)(await s.Pedir("GET", "/cupos?servicio=cardiologia&franja=manana", marta)).Datos!.AsArray().Last()!["id"]!;
        var reserva = await s.Pedir("POST", "/reservas", marta, new { cupoId = cupo });
        reserva.Es(201);
        (await s.Pedir("POST", "/reservas", julian, new { cupoId = cupo })).Es(409, "cupo_ocupado");
        var ruta = $"/reservas/{reserva.Datos!["reservaId"]}/cancelar";
        (await s.Pedir("POST", ruta, julian)).Es(404, "reserva_inexistente");
        Assert.Equal("Marta Benítez", (string?)(await s.Pedir("GET", "/equipo/agenda", equipo)).Datos![0]!["persona"]);

        // Recorrido completo: cancelar avisa a quienes esperan y el enlace del mensaje reserva.
        Assert.Equal(2, (int)(await s.Pedir("POST", ruta, marta)).Datos!["avisados"]!);
        var enlace = (string)(await s.Pedir("GET", "/mensajes", julian)).Datos!.AsArray().Last()!["enlace"]!;
        Assert.StartsWith("http://sitio.prueba/oferta/", enlace);
        var token = enlace.Split("/oferta/")[1];
        Assert.Equal("disponible", (string?)(await s.Pedir("GET", $"/ofertas/{token}")).Datos!["estado"]);
        (await s.Pedir("POST", $"/ofertas/{token}")).Es(200);
        Assert.Single((await s.Pedir("GET", "/reservas", julian)).Datos!.AsArray());
    }

    [Fact]
    public async Task RechazaDatosInvalidosYPedidosDeOtrosSitiosSinMostrarErroresInternos()
    {
        await using var s = await Sitio.CrearAsync();
        var cookie = await s.Marta();
        foreach (var cuerpo in new object[] { new { cupoId = "1; drop table" }, new { }, new { cupoId = -1 }, new { cupoId = 1, origen = "lista_espera" }, "texto" })
        {
            (await s.Pedir("POST", "/reservas", cookie, cuerpo)).Es(400, "datos_invalidos");
        }
        (await s.Pedir("POST", "/reservas/abc/cancelar", cookie)).Es(400, "datos_invalidos");
        (await s.Pedir("GET", "/cupos?servicio=clinica&franja=noche", cookie)).Es(400, "datos_invalidos");
        (await s.Pedir("POST", "/chat", cookie, new { texto = new string('a', 30_000) })).Es(413, "muy_grande");
        foreach (var origen in new[] { "https://otro.com", "null" })
        {
            (await s.Pedir("POST", "/chat", cookie, new { texto = "hola" }, origen)).Es(403, "origen_invalido");
        }
        foreach (var origen in new[] { s.Direccion.GetLeftPart(UriPartial.Authority), "http://sitio.prueba" })
        {
            (await s.Pedir("POST", "/chat", cookie, new { texto = "hola" }, origen)).Es(200);
        }
    }

    [Fact]
    public async Task ElAsistenteContestaEmergenciasConTextoFijoYCortaElAbuso()
    {
        await using var s = await Sitio.CrearAsync();
        var cookie = await s.Marta();
        var r = await s.Pedir("POST", "/chat", cookie, new { texto = "Tengo un dolor fuerte en el pecho" });
        Assert.Equal("fijo", (string?)r.Datos!["modo"]);
        Assert.Contains("107", (string?)r.Datos["texto"]);
        for (var i = 0; i < 14; i++) (await s.Pedir("POST", "/chat", cookie, new { texto = "hola" })).Es(200);
        (await s.Pedir("POST", "/chat", cookie, new { texto = "hola" })).Es(429, "demasiados_pedidos");
    }

    [Fact]
    public async Task DetenerUnaConsultaExigeSesionDePacienteYUnIdentificadorValido()
    {
        await using var s = await Sitio.CrearAsync();
        var cookie = await s.Julian();
        var consulta = Guid.NewGuid();
        (await s.Pedir("POST", "/chat/detener", cuerpo: new { consulta })).Es(401);
        (await s.Pedir("POST", "/chat/detener", await s.Recepcion(), new { consulta })).Es(403);
        (await s.Pedir("POST", "/chat/detener", cookie, new { consulta = "x" })).Es(400);
        (await s.Pedir("POST", "/chat/detener", cookie, new { consulta })).Es(200);
        (await s.Pedir("POST", "/chat", cookie, new { texto = "hola", consulta })).Es(409, "consulta_detenida");
    }

    [Fact]
    public async Task AdministracionGestionaUsuariosYSiempreQuedaUnaCuentaQueAdministra()
    {
        await using var s = await Sitio.CrearAsync();
        var (recepcion, admin, marta) = (await s.Recepcion(), await s.Admin(), await s.Marta());
        object Alta(string pin = "4321") => new { documento = "20000001", nombre = "Lola Prueba", rol = "cliente", pin };
        foreach (var cookie in new[] { marta, recepcion })
        {
            (await s.Pedir("POST", "/admin/usuarios", cookie, Alta())).Es(403);
            (await s.Pedir("GET", "/admin/usuarios", cookie)).Es(403);
            (await s.Pedir("POST", "/admin/profesionales/ferreyra/baja", cookie, new { confirmar = true })).Es(403);
        }
        (await s.Pedir("GET", "/equipo/agenda", admin)).Es(200); // también puede lo de Recepción
        (await s.Pedir("POST", "/admin/usuarios", admin, Alta(pin: "1"))).Es(400);
        var lola = await s.Pedir("POST", "/admin/usuarios", admin, Alta());
        lola.Es(201);
        (await s.Pedir("POST", "/admin/usuarios", admin, Alta())).Es(409);

        var sesion = await s.Entrar("20000001", "4321");
        var cupo = (int)(await s.Pedir("GET", "/cupos?servicio=clinica", sesion)).Datos![0]!["id"]!;
        (await s.Pedir("POST", "/reservas", sesion, new { cupoId = cupo })).Es(201);
        var usuario = $"/admin/usuarios/{lola.Datos!["id"]}";
        (await s.Pedir("POST", $"{usuario}/baja", admin, new { })).Es(409, "tiene_turnos");
        Assert.Equal(1, (int)(await s.Pedir("POST", $"{usuario}/baja", admin, new { confirmar = true })).Datos!["suspendidos"]!);
        (await s.Pedir("GET", "/reservas", sesion)).Es(401);
        Assert.Equal(1, (int)(await s.Pedir("POST", $"{usuario}/reactivar", admin)).Datos!["recuperados"]!);

        var usuarios = (await s.Pedir("GET", "/admin/usuarios", admin)).Datos!.AsArray();
        Assert.DoesNotContain("pbkdf2", usuarios.ToJsonString());
        // Siempre queda una cuenta que administra; las demás de prueba son usuarios comunes.
        var inicial = $"/admin/usuarios/{Assert.Single(usuarios, u => (bool)u!["protegida"]!)!["id"]}";
        (await s.Pedir("POST", $"{inicial}/baja", admin, new { confirmar = true })).Es(403, "cuenta_protegida");
        (await s.Pedir("PATCH", inicial, admin, new { nombre = "Administración", rol = "cliente" })).Es(403);
        (await s.Pedir("PATCH", inicial, admin, new { nombre = "Administración", rol = "admin", pin = "1234" })).Es(403);
        (await s.Pedir("PATCH", inicial, admin, new { nombre = "Administración", rol = "admin" })).Es(200);

        async Task<string[]> Ofrecidas() => [.. (await s.Pedir("GET", "/negocio")).Datos!["cuentasDemo"]!.AsArray().Select(c => (string)c!["documento"]!)];
        JsonNode IdDe(string nombre) => usuarios.Single(u => (string?)u!["nombre"] == nombre)!["id"]!;
        Assert.Equal(5, (await Ofrecidas()).Length);
        await s.Pedir("POST", $"/admin/usuarios/{IdDe("Carla Medina")}/baja", admin, new { confirmar = true });
        await s.Pedir("PATCH", $"/admin/usuarios/{IdDe("Julián Sosa")}", admin, new { nombre = "Julián Sosa", rol = "cliente", pin = "5555" });
        Assert.Equal(["10000001", "90000001", "90000002"], await Ofrecidas()); // sin la inactiva ni la que cambió su PIN
    }

    [Fact]
    public async Task AdministracionGestionaProfesionales()
    {
        await using var s = await Sitio.CrearAsync();
        var admin = await s.Admin();
        object Alta(string desde, int dia = 6) => new { nombre = "Dra. Prueba", servicioId = "clinica", lugar = "Sede Sur", agenda = new[] { new { dias = new[] { dia }, desde, hasta = "10:00" } } };
        (await s.Pedir("POST", "/admin/profesionales", admin, Alta("9:00"))).Es(400, "datos_invalidos");
        (await s.Pedir("POST", "/admin/profesionales", admin, Alta("09:00", dia: 7))).Es(400, "datos_invalidos");
        (await s.Pedir("POST", "/admin/profesionales", admin, Alta("09:50"))).Es(400, "horario_invalido");
        var alta = await s.Pedir("POST", "/admin/profesionales", admin, Alta("09:00"));
        alta.Es(201);
        var ruta = $"/admin/profesionales/{alta.Datos!["id"]}";
        (await s.Pedir("PATCH", ruta, admin, new { nombre = " Dra. Nueva ", lugar = "Sede Sur" })).Es(200);
        (await s.Pedir("POST", $"{ruta}/baja", admin, new { })).Es(200);
        var guardada = (await s.Pedir("GET", "/admin/profesionales", admin)).Datos!.AsArray().Last()!;
        Assert.Equal(("Dra. Nueva", false, "09:00"), ((string)guardada["nombre"]!, (bool)guardada["activo"]!, (string)guardada["agenda"]![0]!["desde"]!));
        (await s.Pedir("POST", $"{ruta}/reactivar", admin)).Es(200);
        (await s.Pedir("POST", "/admin/profesionales/nadie/reactivar", admin)).Es(404, "recurso_inexistente");
    }

    [Fact]
    public async Task ArrancaAunqueOtroNegocioYaHayaCreadoLasTablasDelMotor()
    {
        await using var s = await Sitio.CrearAsync(sqlPrevio: Motor.Esquema);
        (await s.Pedir("GET", "/ordenes", await s.Marta())).Es(200);
    }

    [Fact]
    public void RearmaElCertificadoAunqueElPanelCambieLosSaltosDeLinea()
    {
        var pem = $"-----BEGIN CERTIFICATE-----\n{new string('A', 64)}\n{new string('B', 20)}\n-----END CERTIFICATE-----\n";
        var dos = pem + pem;
        foreach (var forma in new[] { dos, dos.Replace("\n", " "), dos.Replace("\n", "\\n"), dos.Replace("\n", "\r\n"), dos.Replace("\n", ""), $"\"{dos}\"" })
        {
            Assert.Equal(dos, Entorno.LeerCertificado(forma));
        }
        Assert.Null(Entorno.LeerCertificado(""));
        Assert.Contains("DATABASE_CA", Assert.Throws<InvalidOperationException>(() => Entorno.LeerCertificado("MIIB")).Message);
    }
}
