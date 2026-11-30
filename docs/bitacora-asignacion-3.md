# Bitácora de la Asignación 3

## A3-02 · A3-H01 · Ruta interna en el error de correo

**Gravedad media.** Corrección de Codex a petición del usuario.

**Pedido de origen documentado.** RF-NOT-11 exigía que un Administrador pudiera conocer el estado, los intentos, las fechas y el último error de cada correo. RD-08 ya exigía mensajes comprensibles y sin detalles internos. Los [criterios de P5](criterios-notificaciones-reportes.md#rf-not-11--el-administrador-consulta-el-estado-de-la-cola) concretaron el listado y el detalle. Esos documentos respaldan el alcance original. El registro disponible de OpenCode consiste en las pruebas iniciales recibidas para A3-01.

**Entrega observada.** La base de P5 auditada guardaba `Exception.Message` en `UltimoError` y lo proyectaba en las dos consultas administrativas. El trabajo heredado de OpenCode incluía una prueba del procesador y otra del listado. En A3-01, Codex añadió la variante de detalle y verificó los tres casos. La [auditoría](auditoria-asignacion-3.md) registra por separado las corridas de Codex y los TRX aportados.

**Por qué pasó inadvertido.** Los criterios y las pruebas verificaban estados, metadatos, roles y exclusión del cuerpo. Varias aserciones incluso esperaban el mensaje técnico literal. Faltaba un caso con una excepción que incluyera detalles internos y un correo histórico que la consulta debiera proteger.

**Instrucción de corrección.** A3-02 pidió corregir exclusivamente H01 para los fallos nuevos y los errores históricos, conservando el campo público, la semántica de la cola y las filas existentes.

**Cambios.** Business define un diagnóstico público fijo para fallos de envío. El procesador lo guarda y la proyección compartida de listado y detalle lo usa para cualquier error existente. La marca nula se conserva. El worker registra un aviso controlado ante fallos de lote. Las aserciones antiguas de texto crudo se actualizaron conforme a RD-08 y conservan sus verificaciones de estado e intentos. Las tres reproducciones originales de H01 conservan sus aserciones.

**Verificación.** Los comandos, resultados y archivos TRX antes y después están en la sección A3-02 de la [auditoría](auditoria-asignacion-3.md#a3-02--corrección-de-h01).

**Criterio preventivo.** Se agregó a RF-NOT-11 una comprobación del error controlado al guardar y al consultar listado y detalle, con casos de datos históricos, ausencia de error y limpieza tras un envío exitoso. Se mantienen los criterios de cola y autorización.

**Commit local de H01.** `01e4c2c52f860de60e2e6569624251c1c89ff3eb` (`fix(A3-H01): protege errores de correo`).

## A3-03 · A3-H02 · Duración imprecisa en el reporte

**Gravedad media.** Corrección de Codex a petición del usuario.

**Pedido de origen documentado.** RF-REP-02 exige un reporte que responda una pregunta del negocio y RF-REP-03 exige agregación real. D-REP-02 eligió las horas por espacio y D-REP-06 definió el redondeo al proyectar.

**Entrega observada y vacío de revisión.** La consulta de P5 sumaba cruces de segundo. Los ejemplos y las pruebas SQL de minutos enteros no detectaban el error que aparece cerca del umbral de redondeo. En A3-01 se conservó la prueba heredada de OpenCode, se separaron sus horarios y se verificó la precisión persistida.

**Instrucción de corrección.** A3-03 pidió conservar todo el rango de horarios admitido y corregir totales y promedios con agregación SQL, filtros y contrato de salida intactos.

**Cambios.** El repositorio suma ticks de 100 ns con aritmética ampliada y el servicio conserva el redondeo de presentación. La regresión verifica también el promedio. Se añadieron casos para casi 24 horas, el intervalo mínimo y el punto medio del total entre espacios.

**Verificación.** La [auditoría](auditoria-asignacion-3.md#a3-03--corrección-de-h02) registra la reproducción previa, las corridas posteriores y sus TRX.

**Criterio preventivo.** D-REP-06 exige ahora cobertura SQL con la precisión completa de `time(7)`, duraciones cercanas al límite diario y un punto medio entre grupos.

**Commit local de H02.** `8620dfa60b5e7046b74cf07a552caa6340648b7b` (`fix(A3-H02): conserva precision de duraciones`).

## A3-04 · A3-H03 · Conflicto concurrente sin controlar

**Gravedad media.** Corrección de Codex a petición del usuario.

**Pedido de origen documentado.** RF-GP-01 define la creación en estado pendiente. D-GP-05 limita las solicitudes pendientes por usuario y permiso. N-12 de P5 exige un conflicto controlado sin una segunda entrega. RF-NOT-01 y D-NOT-09 vinculan la creación ganadora y sus entregas atómicas.

**Entrega observada y vacío de revisión.** El servicio consultaba si había una solicitud pendiente y el índice filtrado garantizaba la unicidad al guardar. La revisión secuencial y la comprobación del índice por separado dejaban sin verificar qué recibía el perdedor si ambas consultas ya habían devuelto `false`.

**Instrucción de corrección.** A3-04 pidió conservar la protección del índice y traducir únicamente su colisión a `SolicitudPendienteExistente`, con las entregas del ganador intactas y sin escrituras residuales en el contexto perdedor.

**Cambios.** Infrastructure reconoce la colisión, retira del seguimiento las escrituras fallidas y emite una señal de Core. Business la traduce al resultado existente. El controlador conserva el mapeo a `409`.

**Verificación.** Los resultados y comandos antes y después constan en la sección A3-04. [Auditoría](auditoria-asignacion-3.md#a3-04--corrección-de-h03)

**Criterio preventivo.** N-15 exige sincronizar después de ambas lecturas SQL negativas, comprobar los dos resultados de negocio, la entrega única, la limpieza del contexto y la propagación de otros fallos de persistencia.

**Commit local de H03.** `4f1f5d4db5e7544cdda418c937ec6b198ba63845` (`fix(A3-H03): controla solicitudes concurrentes`).

## A3-05 · Verificación de cierre

Codex ejecutó las regresiones versionadas sobre el padre real de cada commit, copiando únicamente la clase de prueba correspondiente a un worktree separado. Los tres resultados antes y después, los comandos reproducibles y la cobertura transversal se registran en la [auditoría de A3-05](auditoria-asignacion-3.md#a3-05--verificación-de-cierre).

### A3-O01 · Ruta absoluta en el aviso de respaldo de correo

**Gravedad baja. Estado abierto, sin corrección.** AGENTS.md §8 exige mantener las rutas del sistema fuera de los logs. El transporte de respaldo avisa de su selección y actualmente incluye el directorio absoluto configurado.

**Detección y vacío de revisión.** Codex observó el aviso en el log de la API en Docker aislado con SMTP deshabilitado. El chequeo del log devolvió `Aviso de respaldo con ruta absoluta: True`. La revisión anterior cubría excepciones de envío y respuestas de la cola, así que el aviso de selección inicial del transporte podía pasar inadvertido.

**Impacto y aplazamiento.** El aviso revela el directorio a quien ya puede consultar el log operativo. La observación se limita a esa ruta y el procesamiento de la cola siguió funcionando. Suprimir el argumento del aviso es un cambio independiente de los estados, reintentos y entregas verificados en A3-05. Se documenta la justificación del aplazamiento y queda pendiente la corrección. No hay constancia de aceptación de riesgo.

**Prevención.** Se incorporó a RF-NOT-11 la comprobación preventiva del arranque con SMTP deshabilitado y directorio absoluto ficticio, con un aviso operativo que omita la ruta. [Criterios](criterios-notificaciones-reportes.md#rf-not-11--el-administrador-consulta-el-estado-de-la-cola)
