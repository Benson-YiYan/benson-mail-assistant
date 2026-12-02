# Asistente de correo electrónico para Windows

[简体中文](README.md) · [English](README.en.md) · [Proyecto](../README.es.md)

Cada correo nuevo se convierte en **aviso, remitente, resumen, acciones, contenido de los adjuntos y propuesta de respuesta**. Varios buzones, tu IA, Markdown, búsqueda y filtros. Sin correo nuevo no se llama a la IA. Nunca se envían respuestas automáticamente.

## Instalar

Requiere **Windows 10 / 11 x64**. Descarga `BensonMail-Windows-x64-Setup-<versión>.exe` de [GitHub Releases](https://github.com/Benson-YiYan/benson-mail-assistant/releases/latest). Comprueba `SHA256SUMS.txt`, ejecútalo y elige la ubicación y los accesos directos. Los accesos de la aplicación y del desinstalador que selecciones para el menú Inicio quedan en una misma carpeta con el nombre de la aplicación en el idioma del instalador. Puede actualizar una instalación existente. Al terminar puedes elegir eliminar el instalador cuando se cierre.

El instalador detecta **.NET 8 x64 y Windows App Runtime 1.8 x64 (WinUI 3)**. Reutiliza los compatibles y pide confirmación antes de descargar e instalar los que falten; puede requerir permiso administrativo. Rechazar o fallar la instalación de componentes deja la aplicación anterior sin modificar. Una actualización correcta elimina las copias antiguas de entornos incluidos solo si coinciden rutas registradas y SHA256. Desinstalar no elimina los componentes compartidos del sistema. No necesitas Python ni terminal. API no requiere Codex.

No hay firma de editor del instalador; verifica su origen si Windows avisa. Las versiones corresponden a la hora real de compilación de Pekín, `yyyyMMddHHmm`.

## Idiomas

El instalador de Windows se muestra en **chino simplificado, inglés o español**. La aplicación también admite **Chinglish**. Puedes elegir cualquiera de los cuatro paquetes e instalarlo sin conexión. Las actualizaciones conservan los idiomas instalados.

En Ajustes generales puedes seleccionar un idioma que aún no esté instalado y seguir las indicaciones para instalarlo sin conexión. Si cancelas o hay un error, se conserva el idioma actual. Los informes nuevos mantienen las seis secciones y usan el idioma elegido; los anteriores no cambian. Los borradores siguen el idioma del mensaje entrante.

## Configuración inicial

1. Elige el proveedor, introduce la dirección e inicia sesión en la página oficial. Gmail en el navegador usa Gmail API y no requiere IMAP. Outlook/Microsoft 365 y otros proveedores IMAP requieren activar IMAP. No tienes que registrar una aplicación OAuth ni introducir ID de cliente, secreto, inquilino o token. Otros proveedores pueden exigir contraseña de aplicación o código de autorización. Otro correo necesita servidor, puerto y cifrado. Usa ¿Cómo obtengo un código de autorización?, guarda y prueba.
2. Elige y prueba la IA: API compatible con Chat Completions (URL base, clave y modelo), Codex instalado y con sesión iniciada, o DeepSeek Harness instalado y configurado con soporte `headless --json`. Harness no se incluye ni se descarga. El modo API acepta URL base `/v1` o URL completa `/chat/completions`. Probar la IA puede consumir saldo.
3. Usa Examinar para elegir la carpeta de informes e inicia la supervisión.

Preajustes: 163, 126, Yeah, QQ/Foxmail, Tencent Exmail, Gmail, Outlook/Microsoft 365, iCloud y Yahoo. El inicio de sesión del navegador para Outlook/Microsoft 365 está configurado en esta versión y renueva los tokens automáticamente. Solicita permisos delegados de Exchange para recibir correo por IMAP y enviar respuestas por SMTP tras confirmarlas; la aplicación no usa el permiso POP. Las cuentas de trabajo/escuela pueden requerir aprobación administrativa. La autorización de Gmail usa `gmail.readonly` para leer correo y `gmail.send` para enviar respuestas solo después de confirmarlas. La verificación de permisos de Google sigue pendiente; pueden aparecer avisos y aplicarse el límite actual de usuarios OAuth. No es necesario introducir ID de cliente, secretos, inquilino ni tokens. El contenido de Gmail no se envía a la IA de forma predeterminada. Antes de usar funciones de IA con Gmail, activa el consentimiento de esa cuenta; al desactivarlo se bloquean los envíos posteriores. Consulta la [guía completa del correo](docs/Mail-account-setup-es.txt).

## Supervisión e informes

- Predeterminado: 60 segundos; configurable entre 10 y 86400.
- La primera comprobación registra el punto de partida del buzón; no analiza todos los mensajes antiguos. Los ajustes conservan la carpeta elegida y permiten activar Leer todas las carpetas disponibles que expone el proveedor.
- Con progreso guardado, al reanudar se comprueban los recibidos durante pausas o apagados que permanezcan en la carpeta. Pausa y espera al fin de tareas antes de editar conexiones.
- Activa **Árbol de informes** para recorrer buzón → fecha → remitente → informe; **Subir un nivel** vuelve atrás y desactivarlo restaura la lista plana. La búsqueda y los filtros funcionan en ambas vistas. Nuevos informes: `carpeta/cuenta-receptora/fecha/From dirección-remitente/asunto-hora-de-recepción.md`, con hora de Pekín y nombres sin colisiones. Los informes y respuestas de IA a preguntas sobre correos muestran Markdown: títulos, párrafos, listas anidadas, citas, tablas, bloques de código, enlaces y formatos en línea habituales. El HTML no se ejecuta. Los TXT antiguos siguen disponibles.

Las carpetas de informes solo contienen documentos. Los índices del correo original y los metadatos de adjuntos se guardan en los datos privados de la aplicación; los JSON junto a informes antiguos se trasladan allí automáticamente. Conservar informes al desinstalar también conserva sus originales privados para reinstalar; al eliminar informes se borran esos originales.
- Busca en cuerpo, remitente, nombres de adjuntos e informes locales. Combina filtros de fechas, remitente y adjuntos; no se busca en todo el buzón remoto.
- Abrir informe abre el archivo; Abrir carpeta de informes abre su carpeta.

## Proxy

En Opciones avanzadas de conexión y proxy de cada cuenta elige Directa, Sistema, HTTP CONNECT o SOCKS5. Inicia v2rayN u otro cliente y usa dirección, puerto y protocolo reales. 10808 es solo un ejemplo. Guarda y prueba antes de reanudar. Un fallo no cambia silenciosamente a conexión directa. No necesitas TUN para un proxy explícito. La opción cubre Gmail API, las solicitudes OAuth y las conexiones IMAP/SMTP de otros proveedores; no afecta a la API de IA. No se admiten PAC ni proxies con usuario y contraseña.

## Actualizaciones y desinstalación

Se buscan actualizaciones cada hora o manualmente. Descarga, cancelación, reintento y verificación ocurren dentro de la aplicación; instalar requiere tu acción. Se conservan configuración, informes y opciones de accesos directos. El manifiesto estable está en [`distribution/manifest.json`](../distribution/manifest.json) del repositorio común.

Cerrar la ventana mantiene la supervisión en la bandeja. Pulsa el sobre para restaurar. Salir detiene la sesión actual; el inicio con Windows es opcional.

Desinstala desde el acceso directo del escritorio, desde la opción de desinstalación dentro de la carpeta de la aplicación en el menú Inicio o desde Aplicaciones instaladas de Windows. Si está en ejecución, se pide permiso para cerrarla; espera al fin de procesamiento activo. Los interruptores de conservar configuración e informes tienen etiquetas fijas. Desactivar conservar informes pide otra confirmación antes de borrar. Las credenciales conservadas solo funcionan para el mismo usuario de Windows en el mismo equipo.

## Conexión y datos

Prueba la conexión y consulta fase, tipo de excepción y respuesta del servidor. Para autenticación revisa cuenta y credenciales; para IMAP desactivado, correo web/administrador; para Unsafe Login, avisos de seguridad; para DNS, tiempo de espera o TLS, servidor, puerto, red, hora y proxy. El antiguo mensaje genérico «La operación falló. Revisa configuración y permisos» no demuestra un problema de permisos: actualiza para obtener detalles.

Claves y credenciales se cifran para el usuario actual de Windows. El cuerpo de los mensajes y el texto legible de los adjuntos se envían al servicio de IA elegido solo cuando una función de IA se ejecuta con consentimiento. Gmail requiere activar el consentimiento por cuenta. Las respuestas nunca se envían automáticamente. Escaneos, imágenes, documentos cifrados y formatos no admitidos tienen límites; revisa el original.

## Desarrollo

Código en `windows/` de este repositorio. Consulta [Desarrollo](docs/DEVELOPMENT.md) y [el proyecto](../README.es.md).

## Volver a resumir y preguntar sobre un correo

Selecciona un informe y elige Volver a resumir para generar las seis secciones en el idioma actual de la interfaz. Si falla, se conserva el informe anterior. Se utiliza el índice guardado del correo; los informes antiguos sin ese índice muestran una explicación.

Preguntar sobre este correo permite preguntas de seguimiento y archivos adicionales mediante el selector. Cada correo conserva su propia conversación para continuar después. Los hechos se basan en el correo original y sus adjuntos legibles. Se incluye la conversación, pero los informes generados, respuestas anteriores y resúmenes comprimidos no son pruebas de hechos. Si crece demasiado, se resumen los turnos antiguos, se mantienen los recientes y se indica la compresión. El resumen no conserva cada palabra; el historial completo permanece guardado localmente. Cita y verifica cifras o frases importantes. Las etiquetas internas de fuentes no se muestran en informes ni respuestas del chat.

Los resúmenes automáticos, históricos, regenerados y múltiples ya no tienen un límite fijo de contexto de 60 000 caracteres; si el proveedor publica la ventana del modelo, la comprobación previa usa un presupuesto de tokens y reserva espacio para la respuesta. Si se desconoce el límite, decide el proveedor; las estimaciones predeterminadas del chat solo activan la compresión de mensajes antiguos y no imponen un límite al correo original ni a la pregunta actual. La extracción de archivos, cada pregunta, el transporte de solicitudes y el historial local conservan sus propios límites de recursos; se indica cualquier extracción incompleta.

Estas acciones utilizan la IA configurada y pueden generar costes. Los archivos adicionales se leen solo para extraer texto; los archivos ilegibles o demasiado grandes producen un error explícito. No se envían correos. El historial se guarda en los datos locales de la aplicación. Se elimina al desinstalar, aunque conserves la configuración del correo y de IA; copia antes las conversaciones que necesites.

## Reglas de remitentes y correo no deseado

En Correo y comprobaciones → Bloquear correos, elige una lista negra o una lista blanca. Se omiten los remitentes de la lista negra; la lista blanca solo permite resumir los remitentes incluidos. Una lista blanca vacía omite todos los correos nuevos. Las reglas se aplican a todos los buzones y comparan direcciones completas sin distinguir mayúsculas. Puedes añadir, seleccionar en lote o quitar direcciones.

«No resumir correo no deseado (algunos proveedores pueden no admitirlo)» utiliza marcas explícitas del servidor, cabeceras o los nombres configurados de las carpetas de correo no deseado. Los valores predeterminados son `Spam`, `Junk`, `Junk Email`, `Junk E-mail`, `[Gmail]/Spam`, `垃圾邮件` y `垃圾箱`; todos están activados inicialmente. Desmarca un nombre para desactivarlo sin quitarlo de la lista. Usa el botón «Eliminar» o la eliminación en lote para quitarlo, o restaura los valores predeterminados. Los nombres marcados se comparan completos, sin distinguir mayúsculas, en todas las cuentas; también se omitirá una carpeta normal con el mismo nombre. Quita ese nombre para evitar falsos positivos. Solo se revisan las carpetas que la aplicación lee. Sin indicadores del proveedor no se puede identificar; la opción está desactivada por defecto.

Todos los mensajes omitidos, incluidos los que omiten las reglas de correo no deseado, permanecen en la misma lista local de mensajes omitidos y se agrupan por remitente. Puedes resumir uno o varios con el idioma y la IA actuales. Es una excepción para esa ocasión y no cambia las reglas; los fallos conservan el registro. Eliminar registro solo borra el registro local, nunca el correo original. Las reglas afectan a los mensajes nuevos comprobados y no eliminan informes existentes.

Arrastra el divisor entre el informe y la conversación del correo para ajustar el tamaño de ambas áreas.

## Nuevos flujos y mejoras de fiabilidad

- **Borradores de respuesta:** elige tono, idioma e instrucciones, edita destinatario, asunto y cuerpo y guarda localmente o copia. La aplicación nunca envía el borrador automáticamente.
- **Lectura mejorada de adjuntos:** las imágenes y los PDF escaneados usan primero OCR nativo local; el texto extraído se envía a la IA seleccionada. Hay límites de idioma del sistema, tamaño y calidad; se informa del contenido ilegible y no se garantiza el reconocimiento.
- **Correos históricos:** abre la tarjeta en **Correo y comprobaciones**. Selecciona el buzón y las fechas y consulta la lista. Cada mensaje muestra asunto, remitente y hora de recepción; busca por asunto o remitente. **Seleccionar todo** y **No seleccionar ninguno** afectan a todos los mensajes candidatos; **Seleccionar todos los resultados de búsqueda actuales** marca solo las coincidencias y conserva las selecciones fuera de la búsqueda. También puedes ajustar cada mensaje. **Aplicar las reglas de correo** está activado de forma predeterminada e incluye las listas de bloqueo y permitidos y la regla No resumir correo no deseado; la vista previa indica cuántos mensajes se omiten. Desactívalo para incluir todos los correos aún sin resumir en esta ejecución, sin cambiar las reglas guardadas. Al confirmar, se añaden a la cola y puede haber costes de IA.
- **Indicaciones de resumen y resúmenes de varios correos:** edita Indicaciones de resumen en **Servicio de IA**; añade instrucciones sin sustituir los requisitos de seguridad ni la estructura de seis secciones. Déjalo vacío o pulsa **Restablecer valores predeterminados**; los cambios quedan como borrador hasta guardar la página. En **Informes de correo**, selecciona entre 2 y 100 correos ya leídos con el original guardado, incluso de distintos buzones. Al confirmar, se envían los originales y el texto legible de los adjuntos a la IA actual para crear un informe; puede generar costes. El nombre une los asuntos en el orden de selección con comas inglesas y se guarda en `全部邮箱/多选总结/YYYY-MM-DD/`; el nombre base admite hasta 64 caracteres y termina en `-` si se trunca. En el árbol, recorre Todos los buzones → Resumen múltiple → fecha.
- **Fuentes y preguntas continuas:** consulta el correo original guardado, el texto extraído y sus limitaciones. Las preguntas usan el correo original y sus adjuntos legibles como evidencia; los informes generados y las respuestas anteriores no sustituyen los originales. Se avisa si faltan fuentes de correos antiguos.
- **Notificaciones y horario silencioso:** pausa las notificaciones del sistema independientemente de la supervisión. Durante el horario silencioso, incluso de noche, se siguen comprobando correos y guardando informes.
- **Diagnóstico:** exporta manualmente información operativa sin datos sensibles para resolver problemas; no incluye claves, cuerpos, adjuntos ni conversaciones.
- **Un guardado por página:** los cambios de buzón, IA y Ajustes generales se aplican al guardar su página. Salir con cambios pendientes pide confirmación. El idioma, la carpeta de informes y el inicio de sesión se gestionan en Ajustes generales.
- **Descargas en Windows:** Ajustes generales tiene su propia página. Más tarde cierra el diálogo y mantiene la descarga y su progreso en segundo plano; solo Cancelar la detiene. Las interrupciones permiten reintentar o reanudar; se verifican tamaño y SHA256 y la instalación requiere tu acción.

[简体中文完整指南](docs/Quick-start-zh.txt) · [Complete English guide](docs/Quick-start-en.txt) · [Guía completa en español](docs/Quick-start-es.txt)

## Guía de todas las funciones y ajustes

[Guía completa de uso](docs/Quick-start-es.txt)

## Origen de los costes y saldos de cuenta

Abre **Servicio de IA → Ver registros de uso** para consultar tokens de entrada/salida, costos informados por el proveedor, estimaciones locales y llamadas cubiertas por cada origen. El costo del proveedor tiene prioridad por llamada; esa llamada no se incluye en la estimación local. Si falta, se estima con las tarifas guardadas y el uso de tokens; sin datos suficientes se muestra Desconocido. Las monedas se mantienen separadas y no se inventan ni recalculan importes históricos.

El `usage.cost` oficial de OpenRouter se registra en USD. Una API compatible debe devolver explícitamente `usage.cost` con `cost_currency`, o un objeto cost con `amount` y `currency`. Los demás proveedores siguen usando estimaciones. El importe informado no sustituye a la factura final.

Consultar saldo de cuenta solo se ejecuta al pulsar el botón, admite los endpoints oficiales de DeepSeek y OpenRouter y no genera contenido de IA. El saldo pertenece a toda la cuenta y puede incluir otras aplicaciones; sus cambios no se atribuyen a esta aplicación. OpenRouter exige permisos de administración para consultar el saldo, por lo que puede rechazar una clave normal de inferencia. No sustituyas esa clave por una de administración solo para consultar el saldo. Un error no se presenta como saldo cero.

Chinglish es un idioma opcional para la interfaz que puedes instalar desde el instalador o en Ajustes generales. Representa la pronunciación inglesa con caracteres chinos separados por puntos medios, por ejemplo 喵·瑞泼特斯. La interfaz, las guías y los nuevos resúmenes de IA usan esta forma, incluidos los automáticos, históricos, regenerados y múltiples. Se conservan Markdown, direcciones, enlaces, rutas, nombres de archivo, código, fechas y números. Los borradores de respuesta mantienen el idioma del correo recibido. Se conservan los correos originales y los informes existentes; el chat sobre correos sigue en inglés normal.
