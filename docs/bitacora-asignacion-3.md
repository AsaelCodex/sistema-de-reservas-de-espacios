# Bitácora de la Asignación 3

## A3-02 · A3-H01

**Pedido de origen documentado.** RF-NOT-11 exigía que un Administrador pudiera conocer el estado, los intentos, las fechas y el último error de cada correo. RD-08 ya exigía mensajes comprensibles y sin detalles internos. Los [criterios de P5](criterios-notificaciones-reportes.md#rf-not-11--el-administrador-consulta-el-estado-de-la-cola) concretaron el listado y el detalle. Esos documentos respaldan el alcance original. El registro disponible de OpenCode consiste en las pruebas iniciales recibidas para A3-01.

**Entrega observada.** La base de P5 auditada guardaba `Exception.Message` en `UltimoError` y lo proyectaba en las dos consultas administrativas. El trabajo heredado de OpenCode incluía una prueba del procesador y otra del listado. En A3-01, Codex añadió la variante de detalle y verificó los tres casos. La [auditoría](auditoria-asignacion-3.md) registra por separado las corridas de Codex y los TRX aportados.

**Por qué pasó inadvertido.** Los criterios y las pruebas verificaban estados, metadatos, roles y exclusión del cuerpo. Varias aserciones incluso esperaban el mensaje técnico literal. Faltaba un caso con una excepción que incluyera detalles internos y un correo histórico que la consulta debiera proteger.

**Instrucción de corrección.** A3-02 pidió corregir exclusivamente H01 para los fallos nuevos y los errores históricos, conservando el campo público, la semántica de la cola y las filas existentes.

**Cambios.** Business define un diagnóstico público fijo para fallos de envío. El procesador lo guarda y la proyección compartida de listado y detalle lo usa para cualquier error existente. La marca nula se conserva. El worker registra un aviso controlado ante fallos de lote. Las aserciones antiguas de texto crudo se actualizaron conforme a RD-08 y conservan sus verificaciones de estado e intentos. Las tres reproducciones originales de H01 conservan sus aserciones.

**Verificación.** Los comandos, resultados y archivos TRX antes y después están en la sección A3-02 de la [auditoría](auditoria-asignacion-3.md#a3-02--corrección-de-h01).

**Criterio preventivo.** Se agregó a RF-NOT-11 una comprobación del error controlado al guardar y al consultar listado y detalle, con casos de datos históricos, ausencia de error y limpieza tras un envío exitoso. Se mantienen los criterios de cola y autorización.
