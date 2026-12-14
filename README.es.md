# Mail Assistant · Asistente de correo electrónico

[简体中文](README.md) · [English](README.en.md) · [Descargar](https://github.com/Benson-YiYan/benson-mail-assistant/releases/latest) · [Guía](https://benson-yiyan.github.io/benson-mail-assistant/guide/es/) · [Privacidad](https://benson-yiyan.github.io/benson-mail-assistant/privacy.html)

Organiza el correo entrante en seis secciones: **aviso, remitente, resumen, tareas, contenido de adjuntos y respuesta sugerida**. Interfaz nativa para Mac y Windows, varios buzones y la IA que elijas. También puedes redactar respuestas manualmente.

La aplicación es gratuita. Los costes y condiciones de la API, Codex CLI y DeepSeek Harness dependen del proveedor. La supervisión sin mensajes nuevos ni análisis pendientes no llama a la IA; los chats, la planificación de búsquedas y la generación de borradores sí pueden generar costes.

## Descargar e instalar

| Plataforma | Instalador actual | Requisitos |
| --- | --- | --- |
| Windows x64 | `BensonMail-Windows-x64-Setup-….exe` | Windows 10 / 11 |
| Mac con Apple Silicon | `BensonMail-Mac-AppleSilicon-….dmg` | macOS 14 o posterior |

**[Última versión y notas](https://github.com/Benson-YiYan/benson-mail-assistant/releases/latest)**. La versión actual no incluye un paquete actualizado para Mac Intel; el paquete Apple Silicon no es un instalador Intel. Los nombres incluyen la versión de compilación y se proporciona `SHA256SUMS.txt`.

- **Windows:** ejecuta el EXE y elige ubicaciones, accesos directos, carpeta de informes y espacio de trabajo. Si faltan .NET 8 o Windows App Runtime 1.8, el instalador los descarga con tu consentimiento, progreso real y cancelación; reutiliza componentes compatibles.
- **Mac:** abre el DMG y arrastra la aplicación a Aplicaciones. El paquete no tiene firma Developer ID ni notarización de Apple; comprueba el origen y sigue las indicaciones del sistema.
- Ambos paquetes incluyen su entorno Python. No requieren instalar Python ni Homebrew aparte. Codex CLI y DeepSeek Harness se instalan y configuran por separado.

## Primer uso

1. **Correo:** el acceso de Gmail mediante navegador usa Gmail API; con contraseña de aplicación usa IMAP / SMTP. Outlook / Microsoft 365 mediante navegador usa IMAP / SMTP y puede requerir habilitar IMAP o aprobación administrativa. Otros proveedores utilizan contraseñas de aplicación o códigos de autorización. Se admiten servidores IMAP personalizados y proxies. No necesitas crear una aplicación OAuth ni introducir secretos de cliente. Publicar en producción no equivale a superar la verificación de Google.
2. **IA:** configura una API compatible con Chat Completions, Codex CLI o DeepSeek Harness, con modelo y nivel de razonamiento cuando corresponda. El asistente reutiliza esa configuración. El asistente inicial permite configurar correo e IA.
3. **Informes y supervisión:** elige carpeta e inicia la supervisión; el intervalo predeterminado es de 60 segundos. La primera revisión de un buzón establece el punto de partida sin analizar todo el correo antiguo. Usa el análisis histórico para mensajes anteriores. Al reanudar se continúa desde el progreso guardado, si los mensajes siguen en el ámbito de lectura.

Los modelos de Codex se obtienen mediante `app-server model/list` de la CLI local: el selector muestra nombres y guarda los ID; las opciones de razonamiento proceden del modelo elegido. Puedes usar el modelo predeterminado de la CLI o actualizar la lista. Un modelo guardado que no aparece en la lista se marca «Sin verificar» y no se cambia sin avisar. Los errores de consulta se muestran; los modelos disponibles en la lista aún pueden estar limitados por los permisos de la cuenta. En Windows, selecciona el `codex.exe` nativo; los lanzadores que solo son scripts se rechazan y deben sustituirse. «Probar conexión de IA» envía una solicitud breve y real con el proveedor, modelo y razonamiento guardados mediante la misma ruta que las conversaciones; no se limita a comprobar la sesión. La prueba puede consumir cuota.

Los errores aparecen en un diálogo separado con detalles que se pueden copiar; el área de estado conserva el estado de ejecución. Los fallos repetidos de supervisión se deduplican hasta recuperarse correctamente. El registro conserva el diagnóstico de las comprobaciones en segundo plano; nunca se inventa un código HTTP cuando no hay respuesta del servidor.

Las funciones de IA con Gmail requieren consentimiento explícito por cuenta. **Las respuestas manuales no llaman a la IA.** Una prueba de conexión no verifica todo el proceso de recepción, IA y envío.

## Informes y preguntas sobre correos

| Función | Comportamiento |
| --- | --- |
| Informes y árbol | Informes Markdown y lectura de antiguos informes de texto; organización por buzón receptor, fecha y correo remitente, o lista plana. |
| Búsqueda y filtros | Buscar o Enter inicia la búsqueda, no cada pulsación. Los filtros de fecha, remitente y adjuntos actúan sobre datos locales. |
| Selección múltiple | Se activa desde el menú contextual de un informe. Permite seleccionar todo y usar Acciones en lote para borrar informes o mover originales a la Papelera del buzón. Borrar un informe lo mueve a la papelera del sistema sin eliminar correo remoto. Mover el original a la Papelera del buzón no borra su informe local. |
| Original | Muestra el correo almacenado; el HTML se presenta como texto legible. Mac también permite ver el HTML original; Windows muestra el contenido legible. Si falta el original se informa; un resumen generado no lo sustituye. |
| Enlaces | Un diálogo lista los enlaces. Los hipervínculos usan su texto como título; las URL simples consultan la página pública HTTPS del dominio para obtener su título y usan el dominio si falla; no necesariamente obtienen el título exacto de la página enlazada. Se abren en el navegador predeterminado. Los enlaces de informes y chats también son pulsables. |
| Regenerar / resumen conjunto | Analiza originales con la IA actual o combina varios mensajes; puede generar costes. Si falla la regeneración se conserva el informe anterior. |
| Preguntar sobre un correo | Preguntas sucesivas basadas en originales y adjuntos legibles; Markdown, archivos adicionales, carga de conversaciones y salida progresiva. Se puede consultar el historial o cambiar de conversación durante la generación. |

Ruta habitual: `Correo/buzón-receptor/fecha/From remitente/informe.md`. Se usa la hora de Pekín. Los originales, adjuntos e índices internos se guardan en los datos de la aplicación, sin gestión manual de JSON.

### Responder con IA o manualmente

Al abrir Responder se completan el destinatario y el asunto; se prioriza `Reply-To` si existe. Escribe el cuerpo, elige un buzón guardado, añade adjuntos y guarda o envía: **generar un borrador con IA es opcional**. La generación admite tono e instrucciones adicionales. Mac sigue el idioma de la interfaz; Windows permite elegir otro idioma para el borrador.

El envío manual presenta remitente, destinatario, asunto, cuerpo y adjuntos para confirmar. Gmail OAuth envía mediante Gmail API; las demás conexiones compatibles utilizan SMTP. Un servidor IMAP personalizado no permite deducir automáticamente su servidor SMTP. El envío depende de permisos, red y proxy. Si el resultado es incierto, revisa Enviados antes de reintentar.

## El asistente

- Varias conversaciones, nombre tras el primer mensaje, limpieza de chats vacíos, compresión del contexto, Markdown, salida progresiva y copia de conversaciones como Markdown.
- Selección de buzones, mensajes y archivos. **Para buscar correo remoto hay que seleccionar el buzón**; seleccionar un informe aporta el original de ese mensaje, no acceso a todos los buzones. Se respeta el consentimiento de IA de Gmail.
- Lectura de eventos, horas, etapas, códigos y diagnósticos depurados de los registros conservados, no de cualquier mensaje bruto; propuestas o ejecución de envíos, traslado a Papelera, borrado de informes en lote, agrupación de informes, reglas de entrada y ciertos ajustes.
- Mover a Papelera en Gmail requiere permisos adicionales de modificación; en IMAP depende del soporte de Papelera y MOVE del proveedor.
- Los ajustes admitidos incluyen intervalo, modelo y razonamiento, notificaciones y horas silenciosas, idioma, carpeta de informes, instrucciones de resumen, inicio automático, tarifas y supervisión de buzones. Se excluyen credenciales, destinos de conexión y controles de aprobación del propio asistente. **No puede modificar todos los ajustes.**
- Puede listar carpetas del buzón. Las acciones actuales de conversación no crean, renombran ni borran carpetas del servidor; los grupos de informes y las carpetas del espacio de trabajo son distintos.

### Web, espacio de trabajo y archivos

El menú “+” permite seleccionar materiales y exigir o prohibir por separado búsquedas web, referencias al espacio de trabajo y generación de archivos. Las opciones no especificadas no aparecen en el aviso de selección.

La búsqueda y lectura automática de páginas públicas se activa por defecto en Servicios de IA → ajustes del asistente. La aplicación pide a la IA que planifique consultas y obtiene resultados y texto; no controla tu navegador. Las páginas con inicio de sesión, CAPTCHA o contenido solo JavaScript pueden resultar inaccesibles. La información web no garantiza exactitud.

El espacio de trabajo usa Documentos por defecto y puede trasladarse. Permite organizar carpetas, guardar originales / informes / archivos subidos, leer archivos y generar o modificar formatos compatibles. Genera TXT, Markdown, CSV, DOCX, XLSX y PPTX; la edición directa de texto admite TXT, Markdown y CSV. Office se genera con plantillas de contenido estructurado, no con un editor Office completo. La lectura tiene límites de cantidad, tamaño y contexto; no carga un espacio ilimitado en una sola petición. No ofrece una terminal general ni acceso irrestricto a todo el ordenador.

### Aprobaciones y reglas de entrada

Las operaciones del asistente requieren aprobación por defecto. Los envíos pasan a Revisión de respuestas y las demás acciones a Acciones pendientes. Desmarcar una aprobación permite que la aplicación intente ejecutar directamente la operación. El resultado de la aplicación acredita lo ocurrido, no solo las palabras de la IA. Los borradores en revisión se editan y admiten adjuntos.

Las reglas comparan **cuerpo, asunto, correo remitente o buzón receptor** mediante es / contiene / no contiene. Pueden mover correo, guardar originales, mover a Papelera, descargar adjuntos y responder automáticamente. Varias reglas coincidentes se ejecutan en orden; un traslado o envío a Papelera completado detiene las siguientes. No se aplican automáticamente de nuevo a todo el correo antiguo.

Incluso Responder a todos omite mensajes automáticos, listas de correo, avisos de devolución, spam, mensajes enviados a la propia cuenta y direcciones noreply / no-reply / mailer-daemon / postmaster para evitar bucles.

Las respuestas automáticas pueden generarse con IA o usar texto personalizado fijo, sin IA. Avisar antes de responder las deja pendientes de revisión; desactivarlo permite enviar automáticamente. Es independiente de las aprobaciones de operaciones: **la aplicación sí puede enviar automáticamente si así se configura**.

## Bloqueo, ajustes y datos

- Las listas permitidas / bloqueadas y la política de spam controlan los resúmenes automáticos. Usar el original como informe de correos bloqueados crea informes legibles sin IA; desactivarlo no borra los existentes.
- Guardar ajustes pausa temporalmente la supervisión activa y la restaura después; si estaba pausada, sigue así. Hay notificaciones, horas silenciosas, registros, análisis histórico, exportación de diagnósticos y datos de uso / costes de IA. Las estimaciones no sustituyen la factura del proveedor.
- Los buzones admiten conexión directa, proxy del sistema, HTTP CONNECT o SOCKS5. La IA y la lectura web usan otras rutas de red; no supongas que el proxy del navegador o buzón cubre todas las solicitudes. Conserva etapa, códigos HTTP / SMTP / sistema y versión al informar de errores.
- Las actualizaciones integradas descargan y verifican SHA256 antes de confirmar la instalación; se pueden aplazar o cancelar descargas. El uso distingue costes devueltos por el proveedor de estimaciones. Los servicios oficiales compatibles de DeepSeek / OpenRouter permiten consultar manualmente el saldo; el saldo no representa el gasto de esta aplicación.
- La gestión de buzones de Mac ofrece pruebas de conexión en lote y acceso a autorización del Llavero; los avisos dependen de los permisos y del estado de las credenciales.
- Se admiten chino simplificado, inglés, español y Chinglish mediante datos incluidos o descargables. Los informes nuevos siguen el idioma seleccionado; los originales y los informes existentes no se traducen automáticamente.
- Las credenciales usan el Llavero de macOS o la protección del usuario actual de Windows. Correos, informes, adjuntos, borradores y conversaciones se guardan principalmente en el equipo. La IA recibe los materiales necesarios y la lectura pública contacta con los sitios. No publiques secretos ni correo privado en incidencias.
- El desinstalador ofrece conservar las conversaciones del asistente y el espacio de trabajo, además de opciones separadas para informes y configuración. **No significa conservar todos los chats de preguntas sobre correos.** Exporta lo importante. Borrar informes locales no borra originales del servidor; mover a Papelera sí modifica el correo remoto.

## Importar/exportar EML y notas del asistente

Exportar correo en el menú contextual guarda .eml; la selección múltiple ofrece lo mismo en Acciones en lote y permite elegir carpeta. Se exporta el original completo, no el informe de IA. Los mensajes nuevos guardan una copia exacta; los antiguos pueden recuperarse en modo lectura. Los elementos no verificables muestran error. La exportación en lote evita sobrescribir nombres.

Importar EML en Responder utiliza el contenido como plantilla, conservando HTML, imágenes y adjuntos; no envía el .eml como simple adjunto. Remitente, destinatario y asunto usan los valores confirmados; no se reutilizan automáticamente Cc/Bcc originales. Editar el cuerpo actualiza la plantilla. Las respuestas automáticas también admiten EML y guardan una copia administrada al guardar la regla.

El espacio de trabajo contiene memory.md para memoria y agent.md para instrucciones. Se editan en Servicios de IA → Asistente → Memoria e instrucciones. Ambos se cargan al comenzar y continuar conversaciones y se envían a la IA elegida; no incluyas credenciales. agent.md siempre se incluye y no tiene interruptor por turno. El menú + permite Prohibir / Automático / Exigir actualización de memoria. Prohibir impide cambios; Exigir intenta guardar información fundada e informa si falla.

La migración incluye ambos archivos y se detiene si ya hay notas del mismo nombre. Los cambios simultáneos requieren recargar; el editor permite reparar texto excesivo o inválido. Cada archivo admite hasta 32000 caracteres. Conservar el espacio de trabajo al desinstalar conserva estas notas.

## Guías, verificación y desarrollo

[Guía completa](https://benson-yiyan.github.io/benson-mail-assistant/guide/es/) · [Windows](windows/README.es.md) · [Mac](macos/README.es.md) · [Desarrollo Windows](windows/docs/DEVELOPMENT.md) · [Desarrollo Mac](macos/docs/DEVELOPMENT.md)

La compilación Windows prueba el inicio del programa empaquetado y los procesos de instalación correspondientes; las notas de cada versión delimitan sus verificaciones reales. Las pruebas sin conexión o de conexión no acreditan envíos reales de todos los proveedores. La lectura de adjuntos depende del formato, tamaño, cifrado y calidad del OCR.

Capturas sintéticas; el aspecto puede diferir de la versión actual:

![Informes Windows](docs/images/windows.png)
![Informes Mac](docs/images/macos.png)

[Privacidad](https://benson-yiyan.github.io/benson-mail-assistant/privacy.html) · [Condiciones](https://benson-yiyan.github.io/benson-mail-assistant/terms.html) · [Comunicar un problema](https://github.com/Benson-YiYan/benson-mail-assistant/issues)
