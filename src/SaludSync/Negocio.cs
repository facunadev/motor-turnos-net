using System.Text.RegularExpressions;
using MotorTurnos;

namespace SaludSync;

/// <summary>
/// SaludSync es esta configuración sobre el motor. Para otro rubro se escribe otra
/// clase como esta. Instituciones, profesionales, planes y reglas son inventados.
/// </summary>
public static partial class Negocio
{
    [GeneratedRegex(
        @"dolor (?:muy )?(?:fuerte |intenso |agudo )?(?:de|en el) pecho|opresi[oó]n en el pecho|no pued[eo] respirar|falta (?:de|el) aire"
        + @"|me cuesta respirar|desmay|inconsciente|convulsi|sangr(?:o|a|ado) mucho|hemorragia|un acv|un infarto"
        + @"|suicid|matarme|quitarme la vida",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Urgencia();

    public static readonly ConfigNegocio Config = new()
    {
        Id = "saludsync",
        Nombre = "SaludSync",
        ZonaHoraria = "America/Argentina/Buenos_Aires",
        Servicios =
        [
            new("clinica", "Clínica médica", 20, ["clinico", "clinica", "medico general", "medico clinico", "chequeo"]),
            new("cardiologia", "Cardiología", 30, ["cardiologo", "cardiologa", "corazon", "presion"]),
            new("dermatologia", "Dermatología", 20, ["dermatologo", "dermatologa", "piel", "lunar", "lunares"]),
            new("pediatria", "Pediatría", 20, ["pediatra", "hijo", "hija", "bebe"]),
            new("traumatologia", "Traumatología", 30, ["traumatologo", "traumatologa", "rodilla", "espalda", "hueso"]),
            new("ecografia", "Ecografía", 30, ["eco", "ecografias", "ecografista"]),
        ],
        Recursos =
        [
            new("ferreyra", "Dra. Lucía Ferreyra", "clinica", "Sede Central, consultorio 101", [new([1, 2, 3, 4, 5], "08:00", "12:00")]),
            new("quiroga", "Dr. Martín Quiroga", "clinica", "Sede Norte, consultorio 4", [new([1, 3, 5], "14:00", "18:00")]),
            new("gomez", "Dr. Roberto Gómez", "cardiologia", "Sede Central, consultorio 302", [new([1, 3], "09:00", "12:00")]),
            new("lagos", "Dra. Irene Lagos", "cardiologia", "Sede Norte, consultorio 7", [new([2, 4], "15:00", "18:00")]),
            new("paz", "Dra. Elena Paz", "dermatologia", "Sede Central, consultorio 205", [new([2, 4], "09:00", "12:00")]),
            new("suarez", "Dr. Tomás Suárez", "pediatria", "Sede Central, consultorio 110", [new([1, 2, 4], "09:00", "12:00"), new([3], "14:00", "18:00")]),
            new("rios", "Dr. Andrés Ríos", "traumatologia", "Sede Norte, consultorio 2", [new([1, 5], "10:00", "13:00"), new([3], "15:00", "18:00")]),
            new("eco1", "Lic. Nora Vidal", "ecografia", "Sede Central, diagnóstico por imágenes", [new([1, 2, 3, 4, 5], "08:00", "11:00")]),
        ],
        Reglas = new(DiasVisibles: 21, AnticipacionMinimaMin: 60, HorasMinimasCancelacion: 24, MaxReservasActivas: 5,
            new(MaxAvisos: 5, MinutosVigencia: 20)),
        Conocimiento =
        [
            new("que-llevar", "Qué llevar a la consulta",
                "Llevá tu documento y la credencial del plan. Si tenés estudios anteriores, traelos. Conviene llegar 10 minutos antes."),
            new("cancelacion", "Cancelación de turnos",
                "Podés cancelar desde la app hasta 24 horas antes. Con menos tiempo hay que llamar a la sede. Al cancelar, el turno se ofrece a la lista de espera."),
            new("lista-espera", "Lista de espera",
                "Si no hay horarios, podés anotarte en la lista de espera. Cuando se libera un turno avisamos a varias personas a la vez y lo toma quien confirma primero, dentro de los 20 minutos."),
            new("plan-azul", "Cobertura del Plan Azul",
                "El Plan Azul cubre el 100 % de las consultas en todas las especialidades. Las ecografías tienen un coseguro del 20 %."),
            new("plan-verde", "Cobertura del Plan Verde",
                "El Plan Verde cubre el 100 % de clínica médica y pediatría. Las demás especialidades tienen un coseguro del 30 % y las ecografías necesitan autorización previa."),
            new("sin-cobertura", "Atención particular, sin plan",
                "Si no tenés plan podés atenderte de forma particular. Se paga en recepción con tarjeta, transferencia o efectivo antes de la consulta."),
            new("orden-medica", "Cuándo hace falta orden médica",
                "Las ecografías necesitan una orden médica con diagnóstico, firma y sello, emitida en los últimos 60 días. Podés subir una foto en la sección Órdenes para que la revisemos antes. Las consultas con especialistas no necesitan orden."),
            new("prep-ecografia", "Preparación para una ecografía",
                "Para una ecografía abdominal hacen falta 8 horas de ayuno. Para una ginecológica o renal hay que tomar un litro de agua una hora antes y no orinar. Las demás no llevan preparación."),
            new("pediatria", "Consultas de menores",
                "Las personas menores de 16 años tienen que venir con una persona adulta responsable y con el carnet de vacunas."),
            new("sedes", "Sedes y horarios",
                "La Sede Central atiende de lunes a viernes de 8 a 18. La Sede Norte atiende de lunes a viernes de 9 a 18."),
        ],
        Asistente = new("Sol",
            """
            Atendés a pacientes. No das diagnósticos, no interpretás síntomas ni estudios y no recomendás medicamentos: eso lo hace un profesional.
            Si alguien cuenta un síntoma leve y no sabe qué especialidad pedir, sugerí Clínica médica.
            Si describe algo que puede ser urgente, indicale que llame al 107 o vaya a una guardia, y no le ofrezcas un turno.
            """,
            [new(Urgencia(), "Lo que contás puede ser una urgencia y no conviene esperar un turno. Llamá ahora al 107 (emergencias médicas) o al 911, o andá a la guardia más cercana. Si podés, pedile a alguien que te acompañe.")]),
    };
}
