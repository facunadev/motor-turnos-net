/** Lo que contesta la API en C#. Las fechas viajan como texto ISO en UTC. */
export type Franja = 'manana' | 'tarde' | 'cualquiera';
/** "equipo" atiende turnos y trámites; "admin" además administra usuarios y profesionales. */
export type Rol = 'cliente' | 'equipo' | 'admin';

export interface Persona { id: number; nombre: string; rol: Rol }
export interface Documento { id: string; titulo: string; texto: string }

export interface Cupo {
  id: number;
  servicioId: string;
  servicio: string;
  recurso: string;
  lugar: string;
  inicio: string;
  fin: string;
}

export interface Reserva extends Cupo {
  reservaId: number;
  /** suspendida: la persona o quien atiende está de baja. */
  estado: 'confirmada' | 'suspendida';
  origen: 'web' | 'asistente' | 'lista_espera';
  /** false cuando ya pasó el límite para cancelar sin ayuda. */
  cancelable: boolean;
}

export interface Espera { id: number; servicioId: string; servicio: string; franja: Franja; creada: string }
export interface Mensaje { id: number; texto: string; enlace: string | null; creado: string; leido: boolean }

export interface VistaOferta {
  cupo: Cupo;
  vence: string;
  estado: 'disponible' | 'aceptada' | 'perdida' | 'vencida';
}

export type Tarjeta =
  | { tipo: 'cupos'; cupos: Cupo[] }
  | { tipo: 'reservas'; reservas: Reserva[] }
  | { tipo: 'espera'; servicioId: string; servicio: string; franja: Franja }
  | { tipo: 'fuentes'; fuentes: { id: string; titulo: string }[] };

export interface MensajeChat {
  id: number;
  autor: 'persona' | 'asistente';
  texto: string;
  tarjetas: Tarjeta[];
  /** ia: respondió el modelo. guiado: sin modelo. fijo: respuesta de seguridad. detenida: pregunta que la persona frenó. */
  modo: 'ia' | 'guiado' | 'fijo' | 'detenida';
  creado: string;
}

export interface UsuarioAdmin extends Persona {
  documento: string;
  activa: boolean;
  /** Turnos próximos, confirmados o suspendidos. */
  turnos: number;
  /** La cuenta que garantiza el acceso a Administración. */
  protegida: boolean;
}

export interface RecursoAdmin {
  id: string;
  nombre: string;
  servicioId: string;
  lugar: string;
  /** dias: 0 = domingo ... 6 = sábado. Horas locales "HH:MM". */
  agenda: { dias: number[]; desde: string; hasta: string }[];
  activo: boolean;
  turnos: number;
}

export type Plan = 'azul' | 'verde' | 'particular';
export interface Datos {
  es_orden_medica: boolean;
  estudio: 'ecografia_abdominal' | 'ecografia_renal' | 'ecografia_ginecologica' | 'ecografia_tiroidea' | 'otro' | null;
  diagnostico: string | null;
  fecha: string | null;
  matricula: string | null;
  tiene_firma: boolean;
  tiene_sello: boolean;
}
export interface Orden {
  id: number;
  estado: 'en_revision' | 'aprobada' | 'rechazada';
  plan: Plan;
  datos: Datos | null;
  estudio: string | null;
  leidaPorIA: boolean;
  alertas: { texto: string; regla?: string }[];
  motivo: string | null;
  tieneImagen: boolean;
  creada: string;
}
export interface OrdenEquipo extends Orden { persona: string }
