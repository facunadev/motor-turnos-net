# Motor de turnos con IA, en C#

La versión en C# de [motor-turnos](https://github.com/facunadev/motor-turnos): un motor de turnos que sirve para cualquier negocio y **SaludSync**, el sitio de turnos médicos construido encima. Trabajo del curso de Inteligencia Artificial para Programadores (UTN FRBA, Centro de e-Learning). Todas las personas, planes y turnos son inventados.

## Probarlo

Hace falta [Docker](https://www.docker.com/products/docker-desktop/). Un solo comando levanta la base y el sitio:

```bash
docker compose up --build
```

Después, abrir <http://localhost:8080>. En la pantalla de ingreso hay cuentas de prueba de paciente, Recepción y Administración. La primera vez tarda unos minutos porque descarga todo.

`docker compose down` lo apaga. Con `docker compose down --volumes` además se borran los datos.

## Qué incluye

**1. El motor (`src/MotorTurnos`).** No sabe nada de medicina:

- **Agenda y reservas** sin doble reserva, aunque dos personas toquen el mismo horario a la vez.
- **Lista de espera activa:** cuando alguien cancela, se avisa a varias personas y el turno es de la primera que confirma.
- **Mensajería simulada:** los avisos se ven dentro de la app. Conectar un canal real es escribir una clase que cumpla `ICanal`.
- **Chatbot con function calling:** la IA busca turnos y propone; reservar y cancelar lo confirma siempre la persona con un botón. "Detener" corta la consulta también en el servidor.
- **RAG híbrido:** antes de responder busca en los textos del negocio, por palabras y por significado (embeddings).
- **Usuarios y roles**, con bajas que suspenden los turnos y se pueden deshacer.
- **Control de la IA:** quita datos personales, limita el gasto y registra latencia y tokens.

**2. SaludSync (`src/SaludSync` y `web`).** Usa el motor y le agrega especialidades, reglas de cobertura, pantallas y **lectura de órdenes médicas**: la IA transcribe la foto, reglas fijas marcan lo que falta y una persona aprueba o rechaza.

## Qué cambió al pasar a C#

| Parte | Versión en TypeScript | Esta versión |
| --- | --- | --- |
| Motor | TypeScript, funciones | C# (.NET 10), una clase por tema reunidas en `Motor` |
| API | Hono en funciones de Netlify | ASP.NET Core, un servidor que también entrega la web |
| Base | PostgreSQL; embebida para desarrollar | PostgreSQL; con Docker para desarrollar |
| Consultas | SQL escrito a mano | El mismo SQL, con Npgsql y Dapper |
| Validación | Zod | Tipos de C# estrictos y la interfaz `IValidable` |
| Cortar una consulta | `AbortSignal` | `CancellationToken` |
| PIN guardado | scrypt | PBKDF2, que viene incluido en .NET |
| Web | React | La misma |

Las reglas, los textos y las rutas de la API son los mismos. Como el PIN se guarda de otra forma, cada versión necesita **su propia base**: no hay que apuntar esta a la base de la otra.

## Cómo está organizado

| Carpeta | Contenido |
| --- | --- |
| `src/MotorTurnos` | El motor. No menciona pacientes ni médicos. |
| `src/SaludSync` | `Negocio.cs` define el rubro; además, la API y las órdenes médicas. |
| `web` | Las pantallas, en React. |
| `ejemplos/Peluqueria` | Otro rubro sobre el mismo motor, para mostrar que se reutiliza. |
| `evaluacion` | Mide el modelo de IA con 25 órdenes inventadas y el RAG con 25 preguntas. |
| `tests` | Pruebas del motor, de la API y del recorrido en un navegador. |

```mermaid
flowchart LR
  Web["Web (React)"] --> API["API (ASP.NET Core)"]
  API --> Motor["Motor de turnos (C#)"]
  Config["Negocio.cs"] -.configura.-> Motor
  Motor --> BD[("PostgreSQL")]
  Motor --> Canal["Canal de mensajes (simulado)"]
  API --> Ordenes["Órdenes médicas"]
  Ordenes --> BD
  Ordenes -->|"foto"| LLM
  Motor --> Asistente["Asistente"]
  Asistente -->|"solo lectura"| BD
  Asistente -->|"texto anonimizado"| LLM["Modelo de IA: nube u Ollama"]
```

Para otro negocio: copiar `Negocio.cs` y cambiar servicios, profesionales, horarios, reglas e información.

## Programar

Hacen falta el [SDK de .NET 10](https://dotnet.microsoft.com/download), Node 22.18 o más nuevo y Docker para la base.

```bash
docker compose up -d base                      # la base, en el puerto 5433
dotnet run --project src/SaludSync             # la API, en http://localhost:3001
npm --prefix web install
npm --prefix web run dev                       # la web, en http://localhost:5173
dotnet run --project ejemplos/Peluqueria       # el motor con otro rubro
```

### Pruebas

Con la base levantada:

```bash
dotnet test --project tests/MotorTurnos.Pruebas
dotnet test --project tests/SaludSync.Pruebas
```

Cada prueba crea su propia base y la borra al terminar. Las de concurrencia lanzan reservas simultáneas de verdad contra PostgreSQL.

Las del navegador necesitan la web construida y, la primera vez, descargar Chromium:

```bash
npm --prefix web run build
dotnet build tests/SaludSync.Navegador
pwsh tests/SaludSync.Navegador/bin/Debug/net10.0/playwright.ps1 install chromium
dotnet test --project tests/SaludSync.Navegador
```

GitHub Actions corre todo esto en cada cambio y además levanta el sitio con Docker.

## Usar IA

Sin modelo configurado, el asistente funciona en **modo guiado**, por palabras clave, y las órdenes se cargan a mano. Para usar IA, copiar `.env.example` como `.env` y completar `IA_URL`, `IA_MODELO` e `IA_CLAVE`. Sirve cualquier servicio compatible con el formato de OpenAI: Gemini, Groq u Ollama.

| Técnica | En pocas palabras |
| --- | --- |
| Function calling | El modelo pide datos a funciones del código en lugar de inventarlos |
| RAG y embeddings | Busca en los textos propios antes de responder, también por significado |
| Visión | Lee los datos de una foto con un formato fijo |
| IA local | El mismo código puede usar Ollama |

### Medir un modelo

```bash
dotnet run --project evaluacion -- ordenes     # las 25 órdenes; "ordenes 3" lee solo tres
dotnet run --project evaluacion -- rag
```

La búsqueda **por palabras** encuentra el texto correcto en 13 de 20 preguntas, igual que la versión en TypeScript. Las mediciones con Gemini (18 de 20 órdenes sin errores, 18 de 20 preguntas con RAG híbrido) se hicieron con la versión en TypeScript. Esta le envía al modelo las mismas instrucciones, pero **falta repetir la medición acá**.

## Seguridad

| Riesgo | Medida | Dónde |
| --- | --- | --- |
| Inyección de prompts (OWASP LLM01) | El modelo solo tiene herramientas de lectura, limitadas a la persona de la sesión, y sus argumentos se validan. Al leer órdenes solo puede completar campos fijos, y aprueba una persona. | `IA/Herramientas.cs`, `Ordenes.cs` |
| Datos personales hacia terceros | Se quitan nombre, documento, teléfono y correo antes de llamar al modelo. Lo que la persona cuente en texto libre sí se envía, y la foto de una orden va completa: por eso solo se usan órdenes inventadas. Las fotos se borran a los 7 días. | `IA/Privacidad.cs` |
| Abuso y gasto (OWASP API4) | Límites por IP y por persona, tope diario de tokens y corte ante errores repetidos. | `Limites.cs`, `IA/ControlIA.cs` |
| Claves expuestas | Solo en variables de entorno; `.env` está excluido de Git. En producción, si falta una clave, el sitio no arranca. | `Entorno.cs` |
| Acceso a turnos ajenos (OWASP API1) | Cada consulta filtra por la sesión. Un turno ajeno responde igual que uno inexistente. | `Cancelaciones.cs` |
| Funciones de más privilegio (OWASP API5) | Toda ruta exige sesión salvo que se la marque como pública, y el rol se controla antes de leer los datos. | `Acceso.cs`, `Rutas.cs` |
| Enlaces alterados | Firma HMAC-SHA256 con vencimiento. | `Firma.cs` |

## Publicarlo

Todavía no está publicado. Netlify no ejecuta .NET, así que hace falta un servicio que acepte contenedores: el `Dockerfile` ya arma una sola imagen con la API y la web, que escucha en el puerto 8080.

1. Crear una base PostgreSQL nueva, por ejemplo otro proyecto de Supabase.
2. Cargar las variables `SECRETO`, `DATABASE_URL`, `URL_BASE`, `DATABASE_CA` si la base la pide y las `IA_*` (ver `.env.example`).
3. Si el servicio pone un proxy delante del sitio, como hace la mayoría, agregar `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`. Sin eso, los límites por IP tratarían a todas las personas como una sola.

Las tablas y las cuentas de prueba se crean solas al arrancar. Una tarea interna mantiene la agenda al día.
