namespace MotorTurnos;

/// <summary>Alta, baja y modificación de personas y de quienes atienden.</summary>
public sealed class Administracion(Contexto ctx, Agenda agenda, Mensajeria mensajeria)
{
    /// <summary>Reservas de turnos que todavía no terminaron. Espera @negocio y @t.</summary>
    private const string Proximas =
        "from turnos.reservas r join turnos.cupos c on c.id = r.cupo_id where r.negocio_id = @negocio and c.fin > @t";

    private string Negocio => ctx.Config.Id;

    private static string Plural(int n) => n == 1 ? "un turno próximo" : $"{n} turnos próximos";

    // --- Personas ---

    private sealed class FilaUsuario
    {
        public int Id { get; init; }
        public string Documento { get; init; } = "";
        public string Nombre { get; init; } = "";
        public string Rol { get; init; } = "";
        public bool Activa { get; init; }
        public int Turnos { get; init; }
    }

    public async Task<List<Usuario>> ListarUsuariosAsync()
    {
        var filas = await ctx.Db.ListarAsync<FilaUsuario>(
            $"""
            select p.id, p.documento, p.nombre, p.rol, p.activa,
                   (select count(*)::int {Proximas} and r.persona_id = p.id and r.estado <> 'cancelada') as turnos
            from turnos.personas p where p.negocio_id = @negocio order by p.activa desc, p.nombre, p.id limit 500
            """, new { negocio = Negocio, t = ctx.Ahora });
        return filas.ConvertAll(f => new Usuario(f.Id, f.Documento, f.Nombre, Enums.Leer<Rol>(f.Rol), f.Activa, f.Turnos));
    }

    /// <param name="pin">null = conserva el que tenía.</param>
    public async Task EditarUsuarioAsync(int id, string nombre, Rol rol, string? pin = null)
    {
        var pinHash = pin is null ? null : Pin.Hashear(pin);
        await ctx.Db.TransaccionAsync(async q =>
        {
            var previo = await q.PrimeroAsync<string>(
                "select rol from turnos.personas where id = @id and negocio_id = @negocio for no key update", new { id, negocio = Negocio })
                ?? throw UsuarioInexistente();
            if (previo != rol.Texto())
            {
                var n = await q.PrimeroAsync<int>(
                    $"select count(*)::int {Proximas} and r.persona_id = @id and r.estado <> 'cancelada'", new { negocio = Negocio, t = ctx.Ahora, id });
                if (n > 0) throw new ErrorTurnos("tiene_turnos", $"Tiene {Plural(n)}. Cancelalos antes de cambiar el rol.");
            }
            await q.EjecutarAsync(
                "update turnos.personas set nombre = @nombre, rol = @rol, pin_hash = coalesce(@pinHash, pin_hash) where id = @id",
                new { id, nombre, rol = rol.Texto(), pinHash });
        });
    }

    private sealed class Estado
    {
        public string Nombre { get; init; } = "";
        public bool Activo { get; init; }
    }

    /// <summary>
    /// Da de baja a una persona. Si tiene turnos próximos, sin "confirmar" avisa y no cambia
    /// nada; con "confirmar" los suspende. Suspender conserva el lugar: no se ofrece a otros.
    /// Devuelve cuántos turnos suspendió.
    /// </summary>
    public async Task<int> DesactivarUsuarioAsync(int id, bool confirmar)
    {
        var suspendidos = await ctx.Db.TransaccionAsync(async q =>
        {
            // El mismo bloqueo que usa reservar: no puede entrar un turno nuevo en el medio.
            var p = await q.PrimeroAsync<Estado>(
                "select nombre, activa as activo from turnos.personas where id = @id and negocio_id = @negocio for no key update",
                new { id, negocio = Negocio }) ?? throw UsuarioInexistente();
            if (!p.Activo) return 0;
            var turnos = await q.ListarAsync<TurnoProximo>(
                $"""
                select r.id, c.inicio, (select nombre from turnos.recursos where negocio_id = @negocio and id = c.recurso_id) as con
                {Proximas} and r.persona_id = @id and r.estado = 'confirmada' order by c.inicio
                """, new { negocio = Negocio, t = ctx.Ahora, id });
            if (turnos.Count > 0 && !confirmar) throw AvisoDeTurnos(p.Nombre, turnos);
            await q.EjecutarAsync("update turnos.personas set activa = false where id = @id", new { id });
            var cambiadas = await SuspenderAsync(q, turnos);
            if (cambiadas.Count > 0)
            {
                await mensajeria.EncolarAsync(q, id, $"Tu cuenta está dada de baja. Tus turnos quedan suspendidos ({cambiadas.Count}) hasta que se reactive.");
            }
            return cambiadas.Count;
        });
        await mensajeria.DespacharAsync();
        return suspendidos;
    }

    /// <summary>Devuelve cuántos turnos volvieron a quedar confirmados.</summary>
    public async Task<int> ReactivarUsuarioAsync(int id)
    {
        var recuperados = await ctx.Db.TransaccionAsync(async q =>
        {
            var filas = await q.EjecutarAsync(
                "update turnos.personas set activa = true where id = @id and negocio_id = @negocio", new { id, negocio = Negocio });
            if (filas == 0) throw UsuarioInexistente();
            var vueltos = await RecuperarAsync(q, "r.persona_id = @id", new { negocio = Negocio, t = ctx.Ahora, id });
            if (vueltos.Count > 0) await mensajeria.EncolarAsync(q, id, $"Tu cuenta está activa otra vez. Turnos recuperados: {vueltos.Count}.");
            return vueltos.Count;
        });
        await mensajeria.DespacharAsync();
        return recuperados;
    }

    // --- Quienes atienden ---

    private sealed class FilaRecurso
    {
        public string Id { get; init; } = "";
        public string Nombre { get; init; } = "";
        public string ServicioId { get; init; } = "";
        public string Lugar { get; init; } = "";
        public string Agenda { get; init; } = "";
        public bool Activo { get; init; }
        public int Turnos { get; init; }
    }

    public async Task<List<RecursoAdmin>> ListarRecursosAsync()
    {
        var filas = await ctx.Db.ListarAsync<FilaRecurso>(
            $"""
            select rec.id, rec.nombre, rec.servicio_id, rec.lugar, rec.agenda, rec.activo,
                   (select count(*)::int {Proximas} and c.recurso_id = rec.id and r.estado <> 'cancelada') as turnos
            from turnos.recursos rec where rec.negocio_id = @negocio order by rec.activo desc, rec.nombre, rec.id
            """, new { negocio = Negocio, t = ctx.Ahora });
        return filas.ConvertAll(f => new RecursoAdmin(
            f.Id, f.Nombre, f.ServicioId, f.Lugar, Json.Leer<List<Bloque>>(f.Agenda), f.Activo, f.Turnos));
    }

    public async Task<string> CrearRecursoAsync(string nombre, string servicioId, string lugar, IReadOnlyList<Bloque> bloques)
    {
        var servicio = ctx.Config.ExigirServicio(servicioId);
        if (bloques.Any(b => (Hora(b.Hasta) - Hora(b.Desde)).TotalMinutes < servicio.DuracionMin))
        {
            throw new ErrorTurnos("horario_invalido", $"El horario tiene que alcanzar para un turno de {servicio.DuracionMin} minutos.", 400);
        }
        var id = Guid.NewGuid().ToString();
        await ctx.Db.EjecutarAsync(
            """
            insert into turnos.recursos (negocio_id, id, nombre, servicio_id, lugar, agenda)
            values (@negocio, @id, @nombre, @servicioId, @lugar, @agenda::jsonb)
            """, new { negocio = Negocio, id, nombre, servicioId, lugar, agenda = Json.Escribir(bloques) });
        await agenda.GenerarAsync();
        return id;

        // TimeSpan y no TimeOnly: la resta de TimeOnly da la vuelta al reloj y nunca es negativa.
        static TimeSpan Hora(string hora) => TimeSpan.ParseExact(hora, @"hh\:mm", null);
    }

    public async Task EditarRecursoAsync(string id, string nombre, string lugar)
    {
        var filas = await ctx.Db.EjecutarAsync(
            "update turnos.recursos set nombre = @nombre, lugar = @lugar where negocio_id = @negocio and id = @id",
            new { negocio = Negocio, id, nombre, lugar });
        if (filas == 0) throw RecursoInexistente();
    }

    /// <summary>Igual que la baja de una persona; además, sus horarios libres dejan de ofrecerse.</summary>
    public async Task<int> DesactivarRecursoAsync(string id, bool confirmar)
    {
        var suspendidos = await ctx.Db.TransaccionAsync(async q =>
        {
            var rec = await q.PrimeroAsync<Estado>(
                "select nombre, activo from turnos.recursos where negocio_id = @negocio and id = @id for no key update",
                new { negocio = Negocio, id }) ?? throw RecursoInexistente();
            if (!rec.Activo) return 0;
            var turnos = await q.ListarAsync<TurnoProximo>(
                $"""
                select r.id, c.inicio, (select nombre from turnos.personas where id = r.persona_id) as con
                {Proximas} and c.recurso_id = @id and r.estado = 'confirmada' order by c.inicio
                """, new { negocio = Negocio, t = ctx.Ahora, id });
            if (turnos.Count > 0 && !confirmar) throw AvisoDeTurnos(rec.Nombre, turnos);
            await q.EjecutarAsync("update turnos.recursos set activo = false where negocio_id = @negocio and id = @id", new { negocio = Negocio, id });
            var cambiadas = await SuspenderAsync(q, turnos);
            foreach (var (persona, n) in cambiadas.CountBy(p => p))
            {
                await mensajeria.EncolarAsync(q, persona,
                    $"{rec.Nombre} no atiende por ahora. Suspendimos {(n == 1 ? "tu turno" : $"tus {n} turnos")}: te avisamos si vuelve. También podés cancelar y elegir otro horario.");
            }
            return cambiadas.Count;
        });
        await mensajeria.DespacharAsync();
        return suspendidos;
    }

    public async Task<int> ReactivarRecursoAsync(string id)
    {
        var recuperados = await ctx.Db.TransaccionAsync(async q =>
        {
            var nombre = await q.PrimeroAsync<string>(
                "update turnos.recursos set activo = true where negocio_id = @negocio and id = @id returning nombre", new { negocio = Negocio, id })
                ?? throw RecursoInexistente();
            var vueltos = await RecuperarAsync(q, "c.recurso_id = @id", new { negocio = Negocio, t = ctx.Ahora, id });
            foreach (var (persona, n) in vueltos.CountBy(p => p))
            {
                await mensajeria.EncolarAsync(q, persona,
                    $"{nombre} vuelve a atender. {(n == 1 ? "Tu turno está confirmado" : $"Tus {n} turnos están confirmados")} otra vez.");
            }
            return vueltos.Count;
        });
        await agenda.GenerarAsync();
        await mensajeria.DespacharAsync();
        return recuperados;
    }

    // --- Compartido ---

    private sealed class TurnoProximo
    {
        public int Id { get; init; }
        public DateTime Inicio { get; init; }
        public string Con { get; init; } = "";
    }

    private ErrorTurnos AvisoDeTurnos(string nombre, List<TurnoProximo> turnos)
    {
        var n = turnos.Count;
        var lista = string.Join("; ", turnos.Take(5).Select(t => $"{ctx.Legible(t.Inicio)} ({t.Con})"));
        var resto = n > 5 ? $" y {n - 5} más" : "";
        return new("tiene_turnos",
            $"{nombre} tiene {Plural(n)}: {lista}{resto}. Si seguís, {(n == 1 ? "queda suspendido" : "quedan suspendidos")} hasta la reactivación.");
    }

    /// <summary>Devuelve a quién pertenece cada turno suspendido.</summary>
    private static Task<List<int>> SuspenderAsync(IConsulta q, List<TurnoProximo> turnos) => q.ListarAsync<int>(
        "update turnos.reservas set estado = 'suspendida' where id = any(@ids) and estado = 'confirmada' returning persona_id",
        new { ids = turnos.Select(t => t.Id).ToArray() });

    /// <summary>Vuelve a confirmar lo suspendido que sigue en el futuro, si las dos partes están activas.</summary>
    private static Task<List<int>> RecuperarAsync(IConsulta q, string filtro, object valores) => q.ListarAsync<int>(
        $"""
        update turnos.reservas r set estado = 'confirmada'
        from turnos.cupos c, turnos.recursos rec, turnos.personas p
        where c.id = r.cupo_id and rec.negocio_id = c.negocio_id and rec.id = c.recurso_id and p.id = r.persona_id
          and r.negocio_id = @negocio and c.inicio > @t and r.estado = 'suspendida' and rec.activo and p.activa and {filtro}
        returning r.persona_id
        """, valores);

    private static ErrorTurnos UsuarioInexistente() => new("usuario_inexistente", "No encontramos ese usuario.", 404);
    private static ErrorTurnos RecursoInexistente() => new("recurso_inexistente", "No encontramos ese registro.", 404);
}
