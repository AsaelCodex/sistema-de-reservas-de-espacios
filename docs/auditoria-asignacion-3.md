# Asignación 3 · A3-01

## Base auditada y evidencia

El 29 de noviembre de 2026 se verificó la rama `feature/asignacion-3-auditoria`. Tanto `HEAD` como `practica-5` apuntaban a `66a94c01e4ae68156db0672b92c445995e3cfd04`. El estado inicial mostraba únicamente las tres clases A3H sin seguimiento, heredadas de OpenCode. Codex revisó esas clases, amplió H01 al detalle, ajustó la preparación de H02 y coordinó H03 después de ambas lecturas SQL. Las afirmaciones de ejecución se basan en la salida de consola capturada y en los TRX disponibles en el espacio de trabajo.

Entorno de las corridas de Codex en Windows x64, .NET SDK 10.0.401 y SQL Server LocalDB 17.0.4025.3. Se usó `REQUIERE_PERSISTENCIA=1` en el proceso de PowerShell de las corridas. Los casos de persistencia usan bases de prueba aisladas que aplican las migraciones existentes.

| Corrida | Resultado observado | Evidencia |
|---|---|---|
| Suite previa de Codex, excluyendo solo A3H | 829 aprobadas, 1 fallida, 0 omitidas, 830 en total. `Migracion_SobreEsquemaAnterior_ConservaUsuariosYHabilitaPreferencia` falló con `SqlException` por tiempo de espera durante una lectura. | Consola de la corrida inicial. El timeout no demuestra un defecto de migración. |
| H01 individual de Codex | 3 fallos de aserción, 0 omitidos. | Consola, ruta ficticia en `UltimoError` y en ambas proyecciones. |
| H02 individual de Codex | 1 fallo por tiempo de espera de SQL. | Consola. Esta corrida no alcanzó a demostrar la diferencia de duración. |
| H03 individual de Codex | 1 fallo funcional, 0 omitidos. | Consola, `DbUpdateException` con SQL 2601 tras dos lecturas negativas. |
| Repetición individual de la migración, 18:45 UTC−04 | 1 aprobada, 0 fallidas, 0 sin ejecutar. | `TestResults/A3/migracion-preferencia.trx`, aportado en el espacio de trabajo. |
| Reproducciones agrupadas, 18:46 UTC−04 | 5 ejecutadas, 5 fallidas por las aserciones investigadas, 0 sin ejecutar. | `TestResults/A3/reproducciones-a3.trx`, aportado en el espacio de trabajo. |
| Nueva ejecución de la suite previa | Sin resultado registrado al consultar el directorio. | `TestResults/A3/base-sin-a3.trx` no estaba disponible. La repetición individual deja intacto el resultado histórico de 829 + 1. |

Comandos ejecutados por Codex desde la raíz, cada filtro A3H en una invocación separada

```powershell
dotnet test SistemaDeReservas/SistemaDeReservas.sln --filter "FullyQualifiedName!~A3H"
dotnet test SistemaDeReservas/SistemaDeReservas.sln --filter "FullyQualifiedName~A3H01"
dotnet test SistemaDeReservas/SistemaDeReservas.sln --filter "FullyQualifiedName~A3H02"
dotnet test SistemaDeReservas/SistemaDeReservas.sln --filter "FullyQualifiedName~A3H03"
```

Comandos equivalentes para regenerar los TRX aportados. La línea de comando original de esas corridas no está acreditada por los archivos. Ejecutar en un proceso de PowerShell con `REQUIERE_PERSISTENCIA=1`.

```powershell
dotnet test SistemaDeReservas/SistemaDeReservas.sln --filter "FullyQualifiedName~MigracionPreferenciaCorreoPersistenciaTests" --results-directory TestResults/A3 --logger "trx;LogFileName=migracion-preferencia.trx"
dotnet test SistemaDeReservas/SistemaDeReservas.sln --filter "FullyQualifiedName~A3H" --results-directory TestResults/A3 --logger "trx;LogFileName=reproducciones-a3.trx"
```

## Hallazgos confirmados

### A3-H01 · Ruta interna visible en el último error de correo

**Gravedad media.** La vista administrativa divulga detalles del sistema de archivos cuando un error de envío los incluye. La evidencia usa una ruta ficticia y el alcance observado se limita a la proyección de la cola, cuyas dos acciones están restringidas al rol Administrador.

**Requisito y criterio.** RD-08 prohíbe mostrar rutas de archivos en errores visibles. RF-NOT-11 exige registrar el último error y que el Administrador pueda entender qué pasó. Su criterio de P5 exige mostrar `ultimoError` en listado y detalle. El valor puede comunicar la causa con un diagnóstico seguro. La captura cruda en la cola es el origen del dato que se expone. La prueba del procesador comprueba ese punto con un repositorio falso, mientras que el incumplimiento de RD-08 se demuestra en la proyección visible.

**Reproducción.** `A3H01ErrorCorreoExpuestoTests` simula un fallo de escritura con `IOException` y comprueba el estado pendiente tras un intento. Las otras dos ejecuciones preparan un correo fallido con ese error y llaman directamente a `CorreosController.Get` y `GetPorId`. Ambas acciones deben preservar un último error legible y omitir la ruta. No se hizo una petición HTTP para estas reproducciones.

**Obtenido.** En `ProcesadorColaCorreos.cs`, el valor asignado a `UltimoError` conserva el mensaje crudo, incluido el segmento ficticio `correo-salida`. En `CorreosController.cs`, las dos acciones comparten una proyección que devuelve ese valor. El TRX registra el mensaje con la ruta en el primer caso y `Assert.DoesNotContain() Failure: Sub-string found` en listado y detalle. Los tres casos documentan el mismo hallazgo.

**Vacío de revisión.** Los criterios comprobaban estados, intentos, presencia de `ultimoError` y exclusión de credenciales o cuerpos. Faltaba ejercitar ambos puntos de consulta con un error de infraestructura que contuviera una ruta.

**Corrección propuesta.** Guardar un diagnóstico seguro para nuevos fallos y sanear también la proyección de errores previamente guardados. Mantener el campo, los intentos y las transiciones de la cola.

### A3-H02 · La agregación por espacio altera la duración antes de redondearla

**Gravedad media.** El resultado puede alterar las horas informadas y la comparación de uso entre espacios cuando los horarios incluyen fracciones de segundo.

**Requisito y criterio.** RF-REP-02 exige un reporte que responda una pregunta real del negocio. D-REP-02 define esa pregunta en términos de horas de reservas confirmadas o finalizadas y D-REP-06 exige calcular los totales antes de redondear la proyección a dos decimales. RF-REP-03 da el contexto de agregación. La agrupación en SQL existe y el defecto está en la precisión de su medida.

**Reproducción.** `A3H02ReporteDuracionPersistenciaTests` usa SQL Server LocalDB. Prepara dos reservas confirmadas del mismo espacio y fecha sin solapamiento, de 08:00 a 09:00 y de 10:00:00.200 a 10:00:18.100. La segunda pasa por el servicio de creación y sus límites se verifican con una lectura independiente antes de consultar el reporte. Se esperan 2 reservas en el grupo y 1.00 horas tras sumar 1 hora y 17.9 segundos.

**Obtenido.** `ReservaRepository.cs` usa `DateDiffSecond`, que cuenta 18 cruces de segundo en el tramo de 17.9 segundos. `ReservasPorEspacioService.cs` redondea la duración agregada resultante. El TRX agrupado alcanzó la aserción de horas del grupo y registró `Expected: 1,00` y `Actual: 1,01`. El timeout de la corrida individual se conserva como antecedente separado.

**Vacío de revisión.** Las duraciones de los ejemplos eran exactas y la prueba SQL previa ejercitaba minutos. Faltaba un intervalo fraccionario persistido que cambiara el resultado al cruzar el umbral de redondeo.

**Corrección propuesta.** Mantener la agregación en SQL con una unidad que preserve la precisión del horario almacenado y redondear solo al proyectar las horas.

### A3-H03 · El duplicado concurrente escapa como excepción de persistencia

**Gravedad media.** Dos envíos simultáneos válidos de la misma solicitud pueden dejar a uno de los llamadores sin un resultado de conflicto controlado. La base conserva la unicidad y la entrega del evento ganador.

**Requisito y criterio.** RF-GP-01 establece que la creación exitosa nace pendiente. D-GP-05 limita a una solicitud pendiente por usuario y permiso. El escenario N-12 define el rechazo controlado del duplicado y exige cero entregas adicionales. RF-NOT-01, D-NOT-03, D-NOT-07 y D-NOT-09 vinculan la creación con la notificación al Administrador activo, su correo según preferencia y la escritura atómica. La falla se ubica en la respuesta de negocio bajo concurrencia. Las comprobaciones de unicidad y entrega del caso pasan.

**Reproducción.** `A3H03SolicitudDuplicadaConcurrentePersistenciaTests` abre dos contextos y ejecuta dos creaciones de `CrearReserva` para la misma persona. El repositorio de prueba espera después de que cada consulta SQL real devuelve `false`. Solo entonces permite que ambas operaciones continúen. Se espera un resultado `Creada`, otro `SolicitudPendienteExistente` y, al releer la base, una sola solicitud pendiente, una notificación y un correo para el Administrador activo con preferencia habilitada.

**Obtenido.** El TRX registra «Dos lecturas devolvieron false. Quedaron 1 solicitud pendiente, 1 notificación y 1 correo» y `DbUpdateException (SQL 2601)`. La prueba verifica que una operación obtuvo `Creada`. `CrearSolicitudPermisoService.cs` consulta antes de guardar y no traduce el conflicto del índice único filtrado de `AppDbContext.cs`. `SolicitudPermisoRepository.cs` guarda solicitud y entregas en un solo `SaveChangesAsync`. Por inspección, `SolicitudesPermisosController.cs` mapea el resultado `SolicitudPendienteExistente` a `409`. La reproducción se hizo en servicio y SQL, por lo que el código HTTP efectivo de la carrera queda pendiente de verificar.

**Vacío de revisión.** El duplicado secuencial ejercitaba la rama anticipada y la prueba del índice verificaba la protección física. Faltaba comprobar el resultado del servicio con dos lecturas negativas ya completadas y verificar a la vez la entrega del único evento válido.

**Corrección propuesta.** Traducir específicamente el conflicto del índice de solicitudes pendientes al resultado de dominio, conservar la transacción de las entregas y verificar el contrato HTTP bajo concurrencia.

## Cobertura y pendientes

El repositorio contiene `docs/Requerimientos_Core_PIII.pdf`. No se localizó el PDF específico de la Asignación 3. La siguiente revisión usa los escenarios solicitados para A3-01 y los criterios de P5. «Suite previa» indica cobertura por casos existentes ejecutados en la corrida de 830 pruebas, con el timeout de migración registrado arriba.

| Frente | Evidencia disponible y trabajo pendiente |
|---|---|
| Notificaciones propias y ajenas, RD-06 | Suite previa con `NotificacionesHttpTests` y `NotificacionPersistenciaTests`. Incluye bandeja por sesión, rechazo de modificación ajena e idempotencia. Queda pendiente la revisión transversal de todas las operaciones. |
| Preferencia desactivada y ausencia de Administradores activos | Suite previa con `NotificacionesEventosHttpTests` y `EventosNotificacionesPersistenciaTests`. Cubre notificación sin correo y creación sin entregas cuando no hay Administradores activos. |
| Atomicidad de operación, notificación y correo | Suite previa con rollback de escritura en `EventosNotificacionesPersistenciaTests`. H03 agrega evidencia del estado tras la carrera. La verificación HTTP concurrente sigue pendiente. |
| Reintentos y procesamiento consecutivo | Suite previa con `ProcesadorColaCorreosTests` y `ColaCorreosPersistenciaTests`. Cubre tres fallos, ausencia de cuarto intento y procesamiento consecutivo. La concurrencia entre workers queda fuera de D-NOT-12. |
| Entradas inválidas, RD-07 | Suite previa con filtros, preferencias y rangos inválidos en `NotificacionesHttpTests` y `ReportesHttpTests`. Queda pendiente cerrar la revisión transversal de entradas. |
| Reportes vacíos, límites y propietario, RD-06 y RD-11 | Suite previa con `ReportesHttpTests` y `ReportesPersistenciaTests`. Incluye ambos reportes, rangos sin registros, límites de fecha y aislamiento previo a la agregación. Queda pendiente la revisión transversal de la semántica temporal. |
| RD-02, RD-03, RD-08 y RD-10 | Inspección focalizada en los componentes de los hallazgos y confirmación puntual de RD-08 en H01. Quedan pendientes la revisión transversal de capas y dependencias, otras superficies de error y la verificación de credenciales en el historial. |
| Seis frentes acumulados | La suite previa da cobertura automatizada. Queda pendiente documentar la revisión acumulada de activación por cola, inicio y cierre de sesión con rechazo por rol, recuperación, solicitudes, transiciones de reservas y supervivencia de documentos tras `docker compose down` sin `-v`. |

El candidato de destinatarios inválidos en `.eml` permanece sin verificar. No hay resultado disponible para confirmarlo o descartarlo. La evidencia de H03 descarta la duplicación de filas para la carrera ensayada.

Orden propuesto para el trabajo de corrección posterior, un hallazgo por commit con su regresión en verde: H01 por exposición de detalles internos, H03 por el fallo de creación concurrente y H02 por precisión del reporte. La bitácora final de delegación, la revisión de criterios y el cierre de la auditoría quedan pendientes.

## A3-02 · Corrección de H01

El transporte SMTP puede incluir información de conexión en un timeout y el transporte por archivo puede incluir rutas en sus excepciones. El procesador ahora guarda «No se pudo enviar el correo.» mediante la política de Business `ErrorPublicoCorreo`. La consulta aplica esa política en la proyección compartida de listado y detalle, incluso para mensajes crudos históricos. `ultimoError` sigue siendo nulo cuando no hay error y los registros históricos conservan sus valores en almacenamiento. El worker conserva el aviso de error del lote sin registrar el objeto de la excepción.

La captura de fallos sigue excluyendo `OperationCanceledException`. Se conservan los estados, el límite de intentos y la limpieza de `UltimoError` tras un envío exitoso. Las aserciones anteriores que exigían el mensaje técnico literal ahora verifican el diagnóstico controlado según RD-08. Se mantienen las comprobaciones de intentos, estado, datos históricos en almacenamiento y autorización. Se incorporó el criterio preventivo a RF-NOT-11 y se inició la [bitácora](bitacora-asignacion-3.md).

Las siguientes corridas de Codex se ejecutaron desde la raíz con `REQUIERE_PERSISTENCIA=1`. Los TRX se guardaron en `TestResults/A3` con nombres distintos de los aportados en A3-01.

```powershell
dotnet test SistemaDeReservas/SistemaDeReservas.sln --filter "FullyQualifiedName~A3H01" --results-directory TestResults/A3 --logger "trx;LogFileName=h01-antes.trx"
dotnet test SistemaDeReservas/SistemaDeReservas.sln --no-build --filter "FullyQualifiedName!~A3H" --results-directory TestResults/A3 --logger "trx;LogFileName=base-sin-a3.trx"
dotnet test SistemaDeReservas/SistemaDeReservas.sln --filter "FullyQualifiedName~A3H01" --results-directory TestResults/A3 --logger "trx;LogFileName=h01-despues.trx"
dotnet test SistemaDeReservas/SistemaDeReservas.sln --no-build --filter "FullyQualifiedName~Correos|FullyQualifiedName~EnvioCorreo|FullyQualifiedName~ConfiguracionCorreoTests|FullyQualifiedName~ProcesarCola_WhenSmtpFails" --results-directory TestResults/A3 --logger "trx;LogFileName=h01-relacionadas.trx"
dotnet test SistemaDeReservas/SistemaDeReservas.sln --no-build --results-directory TestResults/A3 --logger "trx;LogFileName=a3-02-suite-completa.trx"
```

| Evidencia | Resultado |
|---|---|
| `h01-antes.trx` | 3 fallos de aserción por la ruta ficticia en procesador, listado y detalle. |
| `base-sin-a3.trx` | 830 aprobadas, 0 fallidas, 0 omitidas. Esta nueva corrida de la base es independiente del antecedente de 829 aprobadas y un timeout y de la repetición individual registrada en A3-01. |
| `h01-despues.trx` | 3 aprobadas, 0 fallidas, 0 omitidas. Se ejecutaron las mismas tres reproducciones. |
| `h01-relacionadas.trx` | 45 aprobadas, 0 fallidas, 0 omitidas. Incluye consulta administrativa, transportes y cola con persistencia. |
| `a3-02-suite-completa.trx` | 833 aprobadas, 2 fallidas, 0 omitidas, 835 en total. Los únicos fallos fueron H02 (1.00 esperado y 1.01 obtenido) y H03 (SQL 2601, con una solicitud, una notificación y un correo). |

H01 queda corregido y verificado en el espacio de trabajo. H02 y H03 siguen pendientes de corrección. Se mantienen los pendientes de revisión transversal y acumulada de A3-01.

## A3-03 · Corrección de H02

El esquema SQL usa `time` sin escala explícita, que conserva siete cifras fraccionarias. El repositorio suma la diferencia exacta en ticks de 100 ns con `DATEDIFF(millisecond)` más la diferencia de los componentes de microsegundo y nanosegundo de los extremos. Cada diferencia de milisegundos cabe en `int` porque es menor que 86 400 000. La multiplicación se hace en `bigint` y el sumando se convierte a `decimal` antes de `SUM`. Incluso con el máximo de filas representable por el conteo del reporte, la suma es inferior a 1.86 × 10²¹ ticks.

SQL conserva los filtros, la agrupación y el orden. El repositorio devuelve horas decimales a través del contrato existente. Para sumar varios grupos, el servicio recupera el número entero exacto de ticks de cada total antes de convertir a horas y proyectar. Esto evita que el residuo de representar una división decimal periódica desplace un total situado en el punto medio. La proyección aplica dos decimales, con empate alejándose de cero.

La prueba original mantiene las aserciones de total del grupo y total general. Verifica también el promedio de 0.50 horas. Las pruebas adicionales verifican directamente el agregado SQL antes de redondear para un intervalo de casi 24 horas y otro de un tick, y verifican la proyección de un total de 18 segundos repartido entre grupos.

Corridas de Codex desde la raíz, con `REQUIERE_PERSISTENCIA=1` y TRX en `TestResults/A3`

```powershell
dotnet test SistemaDeReservas/SistemaDeReservas.sln --no-build --filter "FullyQualifiedName~A3H02" --results-directory TestResults/A3 --logger "trx;LogFileName=h02-antes.trx"
dotnet test SistemaDeReservas/SistemaDeReservas.sln --filter "FullyQualifiedName~A3H02" --results-directory TestResults/A3 --logger "trx;LogFileName=h02-despues.trx"
dotnet test SistemaDeReservas/SistemaDeReservas.sln --no-build --filter "FullyQualifiedName~Reporte|FullyQualifiedName~SolicitudesPorEstado|FullyQualifiedName~ReservasPorEspacio" --results-directory TestResults/A3 --logger "trx;LogFileName=h02-reportes.trx"
dotnet test SistemaDeReservas/SistemaDeReservas.sln --no-build --results-directory TestResults/A3 --logger "trx;LogFileName=a3-03-suite-completa.trx"
```

| Evidencia | Resultado |
|---|---|
| `h02-antes.trx` | 1 fallo de aserción en LocalDB. Total de grupo esperado 1.00 y obtenido 1.01. |
| `h02-despues.trx` | 3 aprobadas, 0 fallidas, 0 omitidas. Incluye la reproducción original y los dos casos adicionales. |
| `h02-reportes.trx` | 52 aprobadas, 0 fallidas, 0 omitidas. Incluye pruebas de servicio, HTTP y persistencia. |
| `a3-03-suite-completa.trx` | 836 aprobadas, 1 fallida, 0 omitidas, 837 en total. H01 aprobó sus tres casos. El único fallo fue H03 con SQL 2601 y una solicitud, una notificación y un correo persistidos. |

La corrección de H02 queda verificada en el espacio de trabajo. H03 y la revisión transversal y acumulada siguen pendientes.

## A3-04 · Corrección de H03

H02 quedó registrado en `8620dfa60b5e7046b74cf07a552caa6340648b7b`. La revisión confirmó el agregado SQL sobre `time(7)`, con ampliación antes de multiplicar, suma decimal y los filtros originales. Los TRX de H02 y de la suite de A3-03 coinciden con la sección anterior.

Las dos lecturas previas no bloqueaban la escritura de la otra operación. En la carrera, el índice filtrado rechazaba la escritura del perdedor y EF revertía su lote. El servicio dejaba escapar la excepción.

El índice existente sigue siendo la garantía final. El repositorio usa un solo `SaveChangesAsync` para la solicitud y todas sus entregas. Tras un `DbUpdateException`, retira del seguimiento las entidades de esa creación y conserva las ajenas. Solo transforma un SQL 2601 que identifica la tabla y el índice de solicitudes pendientes. SQL Server identifica el índice en el texto del diagnóstico. Si la tabla o el índice cambian, se debe revisar esa comprobación. Otros fallos de persistencia conservan la excepción original. Business recibe la señal de Core y devuelve `SolicitudPendienteExistente`; la API conserva el mapeo a `409`.

La regresión original conserva la barrera después de las dos lecturas SQL. Verifica además que guardar otra vez en el contexto perdedor escribe cero entidades. Los casos adicionales comprueban dos creaciones independientes, el duplicado secuencial sin otra entrega y la propagación de una colisión de clave primaria SQL 2627. La validación de `409` usa la prueba existente del controlador. La carrera se ejecuta a nivel de servicio y SQL.

Corridas de Codex desde la raíz, con `REQUIERE_PERSISTENCIA=1` y TRX en `TestResults/A3`

```powershell
dotnet test SistemaDeReservas/SistemaDeReservas.sln --no-build --filter "FullyQualifiedName~A3H03" --results-directory TestResults/A3 --logger "trx;LogFileName=h03-antes.trx"
dotnet test SistemaDeReservas/SistemaDeReservas.sln --filter "FullyQualifiedName~A3H03" --results-directory TestResults/A3 --logger "trx;LogFileName=h03-despues.trx"
dotnet test SistemaDeReservas/SistemaDeReservas.sln --no-build --filter "FullyQualifiedName~Solicitud|FullyQualifiedName~Permiso|FullyQualifiedName~Notificacion|FullyQualifiedName~ColaCorreos" --results-directory TestResults/A3 --logger "trx;LogFileName=h03-relacionadas.trx"
dotnet test SistemaDeReservas/SistemaDeReservas.sln --no-build --results-directory TestResults/A3 --logger "trx;LogFileName=a3-04-suite-completa.trx"
```

| Evidencia | Resultado |
|---|---|
| `h03-antes.trx` | 1 fallo. Dos lecturas negativas, una creación, SQL 2601 en la otra operación y una sola solicitud con su notificación y su correo. |
| `h03-despues.trx` | 3 aprobadas, 0 fallidas, 0 omitidas. La carrera terminó con una `Creada` y una `SolicitudPendienteExistente`, una sola entrega y cero escrituras pendientes en el contexto perdedor. |
| `h03-relacionadas.trx` | 229 aprobadas, 0 fallidas, 0 omitidas. Incluye la prueba de traducción a `409` y la prueba de rollback bajo un fallo inducido. |
| `a3-04-suite-completa.trx` | 839 aprobadas, 0 fallidas, 0 omitidas. Incluye H01, H02 y H03. |

H03 queda corregido y verificado en el espacio de trabajo. El commit de H03, la revisión transversal y los seis frentes acumulados siguen pendientes.
