# Mail Assistant · Mac

[简体中文](README.md) · [English](README.en.md) · [Funciones y límites](../README.es.md) · [Último instalador](https://github.com/Benson-YiYan/benson-mail-assistant/releases/latest)

## Instalación

La versión actual admite Mac con Apple Silicon y macOS 14 o posterior. Descarga `BensonMail-Mac-AppleSilicon-….dmg` y arrastra la aplicación a Aplicaciones. No hay paquete actualizado para Mac Intel en esta versión. No requiere Python ni Homebrew aparte. No tiene firma Developer ID ni notarización de Apple; verifica el origen y sigue las indicaciones del sistema al abrirla.

Actualiza según el instalador o las instrucciones del sistema. Las versiones incluyen notas y sumas SHA256; el nombre no acredita por sí solo el origen. Codex CLI y DeepSeek Harness se instalan aparte cuando se usan; el modo API no los necesita.

La exportación EML individual/en lote, las plantillas de envío y memory.md / agent.md se explican en la [guía compartida](../README.es.md).


## Configuración y respuestas

El asistente inicial configura correo e IA. Gmail mediante navegador usa Gmail API; las contraseñas de aplicación usan IMAP / SMTP. La autorización de Outlook incluye recepción IMAP y envío SMTP, sujetos a políticas de la organización. Una prueba de conexión no verifica todas las vías de envío. El asistente reutiliza Servicios de IA; las funciones de IA de Gmail requieren consentimiento por cuenta.

Los modelos de Codex se obtienen mediante `app-server model/list` de la CLI local: el selector muestra nombres y guarda los ID; las opciones de razonamiento proceden del modelo elegido. Puedes usar el modelo predeterminado de la CLI o actualizar la lista. Un modelo guardado que no aparece en la lista se marca «Sin verificar» y no se cambia sin avisar. Los errores de consulta se muestran; los modelos disponibles en la lista aún pueden estar limitados por los permisos de la cuenta. «Probar conexión de IA» envía una solicitud breve y real con el proveedor, modelo y razonamiento guardados mediante la misma ruta que las conversaciones; no se limita a comprobar la sesión. La prueba puede consumir cuota.

Los errores aparecen en un diálogo separado con detalles que se pueden copiar; el área de estado conserva el estado de ejecución. Los fallos repetidos de supervisión se deduplican hasta recuperarse correctamente. El registro conserva el diagnóstico de las comprobaciones en segundo plano; nunca se inventa un código HTTP cuando no hay respuesta del servidor.

Responder en un informe completa destinatario y asunto, con prioridad para Reply-To. Escribe el cuerpo y guarda o confirma el envío sin generar con IA; se admiten adjuntos. Las reglas de respuesta automática usan IA o texto fijo personalizado. Desactivar el aviso previo permite enviar automáticamente. Las acciones del asistente tienen aprobaciones independientes.

## Funciones y datos

La búsqueda, selección total, acciones en lote, originales HTML, enlaces, preguntas sobre correos, asistente, espacio de trabajo, generación de archivos, reglas y límites se describen en el [README compartido](../README.es.md).

Los registros aparecen del más reciente al más antiguo. Al iniciar se recortan por separado el registro principal y el de errores a sus últimas 500 líneas. No se aplica retención de 14 días ni un límite continuo a todos los archivos de registro.

El desinstalador permite conservar conversaciones del asistente y espacio de trabajo, con opciones separadas para informes y configuración. Por defecto conserva informes y conversaciones / espacio de trabajo del asistente, pero no la configuración. Los chats de preguntas sobre correos no están cubiertos por esa opción. Exporta lo importante. Borrar informes locales no elimina correo del servidor; mover originales a la Papelera sí lo modifica.

## Más información

[Guía en línea](https://benson-yiyan.github.io/benson-mail-assistant/guide/es/) · [Compilar y probar](docs/DEVELOPMENT.md) · [Privacidad](https://benson-yiyan.github.io/benson-mail-assistant/privacy.html) · [Incidencias](https://github.com/Benson-YiYan/benson-mail-assistant/issues)
