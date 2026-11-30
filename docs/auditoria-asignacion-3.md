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

## A3-05 · Verificación de cierre

Rama `feature/asignacion-3-auditoria`. Al inicio, H01 y H02 estaban en sus commits y H03 estaba pendiente. Se revisó el diff de H03 y sus TRX de A3-04 (1 fallo antes, 3 aprobadas después y 229 relacionadas). La suite estricta anterior tenía 839 aprobadas. El único cambio de producción incorporado en A3-05 fue registrar la corrección ya verificada de H03 en su propio commit. Se encontró el PDF del Core, pero el PDF específico de la Asignación 3 no estaba disponible en el repositorio. Se usó el alcance indicado por el usuario junto con los requisitos y criterios de P5.

### Regresiones contra el padre real

| Hallazgo | SHA de corrección | SHA padre | Prueba trasladada desde la corrección | Resultado previo observado | Resultado sobre la corrección |
|---|---|---|---|---|---|
| H01 | `01e4c2c52f860de60e2e6569624251c1c89ff3eb` | `66a94c01e4ae68156db0672b92c445995e3cfd04` | `Auditoria/A3H01ErrorCorreoExpuestoTests.cs` | 3 fallos. El procesador guardó la ruta ficticia y el listado y el detalle devolvieron la subcadena prohibida. | 3 aprobadas. |
| H02 | `8620dfa60b5e7046b74cf07a552caa6340648b7b` | `01e4c2c52f860de60e2e6569624251c1c89ff3eb` | `Persistencia/A3H02ReporteDuracionPersistenciaTests.cs` | 1 fallo. `Expected: 1,00`, `Actual: 1,01`. | La reproducción y los dos casos adicionales aprobaron. |
| H03 | `4f1f5d4db5e7544cdda418c937ec6b198ba63845` | `8620dfa60b5e7046b74cf07a552caa6340648b7b` | `Persistencia/A3H03SolicitudDuplicadaConcurrentePersistenciaTests.cs` | 1 fallo. Dos lecturas negativas, una creación, SQL 2601 en la otra y una única solicitud, notificación y correo. | La reproducción y los dos casos adicionales aprobaron. |

Las rutas de las pruebas son relativas a `SistemaDeReservas/SistemaDeReservas.Tests`. En cada caso se creó el worktree con `git worktree add --detach <worktree> <SHA padre>` y se copió desde el árbol corregido la clase de la tabla a la misma ruta relativa. En H01 fue necesario crear primero la carpeta `Auditoria`. El intento inicial sin la carpeta no trasladó la prueba y quedó fuera de la evidencia funcional. La repetición con la carpeta y el archivo correctos produjo los tres fallos esperados. Desde la raíz de cada worktree se ejecutó la línea correspondiente, con `$baseA3` apuntando al directorio absoluto `TestResults/A3` de la rama activa.

```powershell
$env:REQUIERE_PERSISTENCIA = '1'
dotnet test SistemaDeReservas/SistemaDeReservas.sln --filter "FullyQualifiedName~A3H01" --results-directory $baseA3 --logger "trx;LogFileName=h01-padre-real.trx"
dotnet test SistemaDeReservas/SistemaDeReservas.sln --filter "FullyQualifiedName~A3H02_Reporte_NoDebeInflarHorasPorSegundosIncompletos" --results-directory $baseA3 --logger "trx;LogFileName=h02-padre-real.trx"
dotnet test SistemaDeReservas/SistemaDeReservas.sln --filter "FullyQualifiedName~A3H03_CreacionConcurrenteDuplicada_NoDebeLanzarExcepcion" --results-directory $baseA3 --logger "trx;LogFileName=h03-padre-real.trx"
```

### Revisión transversal

| Requisito | Alcance y evidencia |
|---|---|
| RD-02 | Revisión de controladores de notificaciones, correos y reportes. La comparación de propietario y la orquestación de entregas están en los servicios. El cálculo agregado está en los repositorios y el redondeo de presentación en el servicio. |
| RD-03 | Revisión de referencias de proyecto. Core carece de referencias a Business, Infrastructure y API. Las pruebas estrictas construyen los proyectos y ejercitan sus puertos. |
| RD-06 | `NotificacionesHttpTests`, `CorreosHttpTests` y `ReportesHttpTests`. La sesión delimita la bandeja, la marcación, la consulta administrativa y el conjunto que entra a los reportes. |
| RD-07 | Revisión del enlace de modelos y validación de filtros y rangos. La suite verifica respuestas 400 con filtros o cuerpos inválidos, rangos invertidos y fechas con hora. Los extremos válidos del calendario se aceptan. |
| RD-08 | H01 verifica que listado y detalle presenten un diagnóstico seguro, incluso para un correo histórico. Véase también la observación independiente sobre el aviso del transporte de archivo. |
| RD-10 | Se revisaron las fuentes de configuración de SQL, SMTP y WeatherAPI. `git ls-files -- .env` y `git log --all --format=%H -- .env` no devolvieron coincidencias. Se hizo una búsqueda histórica acotada de patrones de claves privadas y tokens conocidos sin mostrar valores y excluyendo `.env`. No hubo coincidencias en ese conjunto de patrones. |
| RD-11 | El procesador y los eventos usan instantes UTC. En LocalDB se verificó el intervalo semiabierto para `CreadaEn` y el intervalo inclusivo de fechas de calendario para las reservas, además de la precisión de `time(7)` y el límite `MaxValue`. |

| Escenario | Capa ejercitada | Resultado |
|---|---|---|
| Propias y ajenas | HTTP en proceso y LocalDB | La bandeja devuelve solo las propias. La marcación propia es idempotente, la ajena devuelve 403 y no cambia la fila. |
| Preferencia desactivada | HTTP en proceso y LocalDB | Se conserva la notificación interna sin correo. Los correos de seguridad se siguen encolando. |
| Sin Administradores activos | Servicio y LocalDB | Se persiste la solicitud y quedan cero entregas. |
| Atomicidad y simultaneidad | LocalDB | Rollback ante escritura inducida y carrera H03 con una creación, un conflicto y una entrega persistida. |
| Reintentos y procesamiento consecutivo | Servicio y LocalDB | Tres fallos llevan a `Fallido`, la cuarta ejecución no envía y dos ejecuciones consecutivas con éxito escriben un solo envío. |
| Entradas vacías o fuera de rango | HTTP en proceso, servicio y LocalDB | Se rechazan con 400 las consultas de reportes inválidas y las preferencias ausentes o de tipo incorrecto. El rango válido en el extremo del calendario se ejecuta sin desbordar. |
| Reportes vacíos, límites y aislamiento | HTTP en proceso y LocalDB | Grupo vacío y totales cero para el período vacío, límites incluidos según el tipo de fecha y datos agregados solo del propietario para Estándar. `usuarioId` y `todos` no amplían el alcance. |

Casos representativos aprobados en la suite estricta: `NotificacionesHttpTests.Get_WithOwnSession_ReturnsOnlyOwnNotificationsWithFilters`, `Put_ForeignNotification_ReturnsForbiddenWithoutChanges`, `NotificacionesEventosHttpTests.CrearSolicitud_WithAdminPreferenceDisabled_OnlyCreatesNotification`, `EventosNotificacionesPersistenciaTests.CrearSolicitud_WithoutActiveAdmins_PersistsRequestOnly` y `CrearSolicitud_WhenBusinessWriteFails_RollsBackNotificationAndEmail`. En cola corrieron `ColaCorreosPersistenciaTests.Procesar_ThreeFailuresInDatabase_MarksFailedAndFourthDoesNotRetry` y `Procesar_TwiceAcrossNewContexts_SendsOnceAndDoesNotDuplicate`. En reportes corrieron `ReportesHttpTests.Reportes_ConQueryDeFechasInvalida_Responden400`, `Reportes_ParametrosDeClienteUsuarioIdOTodos_NoAmplianAlcanceDeEstandar` y `ReportesPersistenciaTests.Reportes_EnSqlServer_SoportanDiaUnicoYExtremoMaxValueSinExcepcion`. Las pruebas HTTP en proceso usan sus dependencias de prueba y se distinguen del recorrido sobre contenedores.

### Observación adicional · A3-O01

**Ruta absoluta en el aviso de respaldo de correo. Gravedad baja. Estado abierto, sin corrección.** `ConfiguracionCorreoSmtp.CrearEnvioCorreo` incluye el directorio configurado en un aviso al seleccionar el transporte por archivo. Con SMTP deshabilitado en el proyecto Compose aislado, la comprobación del log de la API devolvió `Aviso de respaldo con ruta absoluta: True`. AGENTS.md §8 prohíbe incluir rutas del sistema en los logs.

La revisión previa de errores cubría excepciones del transporte, el procesador y las respuestas administrativas. El caso quedó fuera de esa cobertura porque lo produce un aviso de configuración, incluso sin un fallo de envío. La superficie observada fue el log operativo del contenedor. Un lector del log puede conocer la distribución del sistema de archivos. La ruta observada pertenece al entorno aislado y el aviso contiene el directorio, sin contenido de correos ni credenciales.

Se propone aplazar la corrección porque la exposición comprobada requiere acceso al log operativo y se limita al directorio configurado para el modo de archivo. El síntoma no afecta al procesamiento ni a la entrega de la cola, y puede corregirse de forma independiente manteniendo el aviso y omitiendo su argumento de ruta. Esta justificación técnica no constituye aceptación del riesgo. El criterio preventivo añadido a RF-NOT-11 exige revisar el aviso al arrancar con un directorio absoluto ficticio y SMTP deshabilitado.

### Recorrido acumulado en contenedores

Se preparó un proyecto Compose con nombre único, SQL Server y volúmenes exclusivos, y la API en el puerto local 51497. Se usaron valores de prueba generados en memoria para `SQLSERVER_SA_PASSWORD` y `ADMINISTRADOR_INICIAL_CONTRASENA`, una cuenta de Administrador de prueba y un archivo vacío explícito con `--env-file`. El archivo `.env` del usuario quedó fuera del recorrido. Los tokens, códigos y contenidos de los correos de prueba se usaron en memoria.

Para repetirlo, usar el `docker-compose.yml` de README con un proyecto nuevo y un override que reemplace el puerto de API por `127.0.0.1:51497:8080` y ajuste `App__PublicBaseUrl` a ese puerto. Definir el Administrador inicial y la contraseña de SQL Server en el entorno del proceso, con SMTP deshabilitado. El argumento `--env-file` apunta a un archivo vacío elegido para la prueba. Los comandos de arranque y reinicio fueron los siguientes.

```powershell
$composeA3 = @('compose','--env-file',$archivoVacio,'-p',$proyectoA3,'-f','docker-compose.yml','-f',$overrideA3)
docker @composeA3 up --build -d --wait --wait-timeout 210
docker @composeA3 down
docker @composeA3 up -d --wait --wait-timeout 210
docker @composeA3 down
```

En un primer arranque se cortó una conexión inicial y se añadió espera de disponibilidad HTTP. La segunda corrida alcanzó la API y el arnés esperaba 200 al iniciar sesión, aunque el contrato devuelve 201. Ambas incidencias quedaron fuera de la evidencia de los seis frentes.

La tercera corrida terminó con los seis frentes aprobados. Se usó SQL Server en contenedor y el worker real con transporte de archivo. Estos resultados son independientes de los casos unitarios, HTTP en proceso y LocalDB.

| Frente | Acciones sobre la aplicación arrancada | Resultado |
|---|---|---|
| 1. Registro y activación | `POST /api/usuarios`, lectura del `.eml` del worker, consulta administrativa de cola y `GET /activar` con el token del correo. | Registro 201, cola `Enviado`, activación 200. |
| 2. Sesión y rol | `POST /api/sesiones`, consulta a `GET /api/correos` como Estándar, `DELETE /api/sesiones` y consulta posterior a `GET /api/usuarios/yo` con la sesión retirada. | Inicio 201, cola 403, cierre exitoso y sesión anterior 401. |
| 3. Recuperación | `POST /api/recuperacion-contrasena`, lectura del código de su `.eml`, `POST /api/recuperacion-contrasena/cambio` y dos intentos de inicio. | Recuperación y cambio 200, clave anterior 401, inicio con clave nueva 201. |
| 4. Solicitudes | Dos creaciones de solicitantes diferentes. Duplicar una pendiente, aprobar una y rechazar la otra. Intentar rechazar la primera después de aprobarla. | Creaciones 201, duplicado 409, aprobación y rechazo 200, transición prohibida 409. |
| 5. Reservas | Crear con el permiso obtenido, confirmar como Administrador y repetir la confirmación. | Creación 201, confirmación 200, transición repetida 409. |
| 6. Documento | Subir por `POST /api/documentos` con el campo multipart `archivo`, descargar, ejecutar `down` y volver a ejecutar `up` con mismo proyecto y volúmenes. Iniciar sesión y descargar el mismo ID. | Subida 201, ambas descargas 200 y comparación byte a byte idéntica. 17 bytes, SHA-256 `4c573907621176123171699cc462795a788a3ea4dd0126278412301b806f5b2c`. |

**Validación en el flujo público.** En la misma corrida, `POST /api/usuarios` con el correo ficticio `sin-arroba` devolvió 400. Las dos consultas administrativas de cola alrededor del intento tenían el mismo conjunto de IDs.

Se detuvieron los contenedores de prueba con `down` y se conservaron los volúmenes nombrados. Los comandos y extractos son suficientes para cotejar la evidencia sin añadir los TRX ni las credenciales transitorias al repositorio.

### Destinatario inválido en la cola

Se ejecutó `dotnet run --project TestResults/A3/sonda-destinatario/sonda.csproj`. La sonda local fue un proyecto de consola temporal en .NET 10 con referencia al proyecto de pruebas. Para reproducirla, preparar dos instancias independientes de `FakeColaCorreosRepository` y encolar en cada una un `CorreoEnCola` con ID nuevo, destinatario `sin-arroba`, asunto y cuerpo ficticios, estado `Pendiente`, cero intentos y fecha UTC. Conectar cada cola a un `ProcesadorColaCorreos` real.

- **Archivo.** Usar `ArchivoEnvioCorreo` con un directorio de prueba vacío y llamar una vez a `ProcesarAsync`. Devolvió 1, dejó el correo `Enviado` con 0 intentos y error nulo. Se creó un único `.eml` y se comprobó su cabecera `To: sin-arroba`.
- **SMTP.** Usar `SmtpEnvioCorreo` con host `127.0.0.1`, puerto `1`, remitente ficticio válido, sin credenciales ni SSL. La llamada directa a `EnviarAsync` lanzó `FormatException` al construir el destinatario, antes de enviar. Ejecutar cuatro veces `ProcesarAsync` sobre la cola independiente. Todas devolvieron 0. El correo quedó `Pendiente` tras los intentos 1 y 2, pasó a `Fallido` con 3 intentos y siguió en ese estado durante el cuarto ciclo. El último error fue el mensaje público controlado.

El respaldo por archivo acredita la escritura del artefacto local. SMTP valida la dirección antes de iniciar el envío. La diferencia observada es coherente con el propósito de demostración del respaldo y con los criterios de intentos, estado y último error de RF-NOT-09 a RF-NOT-11. El escenario no confirmó un defecto adicional. No se usó una base de datos, se modificaron cuentas ni se contactó a un servidor SMTP externo. El ensayo acredita el procesador y los transportes reales con un repositorio falso.

### Suite estricta y trazabilidad

Se ejecutó desde la raíz, después del commit de H03, en un proceso de PowerShell con `REQUIERE_PERSISTENCIA=1`.

```powershell
dotnet test SistemaDeReservas/SistemaDeReservas.sln --results-directory TestResults/A3 --logger "trx;LogFileName=a3-05-suite-final.trx"
```

Extracto seguro de la corrida final: `Con error: 0, Superado: 839, Omitido: 0, Total: 839`. Los nueve casos de H01, H02 y H03 aprobaron. La corrida final es distinta de los 839 casos aprobados en A3-04, de la primera corrida de referencia con 829 aprobadas y un timeout, de la repetición individual de esa migración y de la segunda corrida de referencia con 830 aprobadas. Los TRX permanecen locales y los resultados y comandos anteriores permiten revisar la evidencia desde un clon. Los cambios posteriores de A3-05 son documentales.

**Dictamen.** La rama está lista para revisión por PR de las tres correcciones una vez revisada e incorporada esta documentación. A3-O01 queda abierto por separado. El contraste directo con el PDF específico queda pendiente de su disponibilidad.

### Contraste final con la Asignación 3

| Entregable | Evidencia y alcance |
|---|---|
| Tres hallazgos con requisito, gravedad, reproducción y evidencia | Las fichas de A3-01 cubren H01 (notificaciones), H02 (reportes) y H03 (solicitudes y entregas). A3-O01 tiene un registro independiente. |
| Un commit por corrección y regresiones antes/después | La tabla de padres reales identifica los tres commits. Las reproducciones fallaron por la causa funcional y los nueve casos de regresión aprobaron en la suite final. |
| Bitácora y prevención | La bitácora enlaza instrucciones, alcance entregado, causa de omisión, responsable de la corrección, SHA y verificación. RF-NOT-11, D-REP-06 y N-15 documentan los criterios incorporados. |
| Comando único de pruebas | README mantiene `dotnet test SistemaDeReservas/SistemaDeReservas.sln` como comando principal. El TRX final registra 839 casos, 55 del grupo de persistencia y 784 restantes. |
| Arranque y seis frentes acumulados | Los seis pasaron contra la API y SQL Server en Compose. La integridad del documento se comprobó tras `down` y `up` con los mismos volúmenes. |

El contraste se hizo con el alcance comunicado por el usuario, incluida la posibilidad de aplazar un hallazgo de gravedad baja con justificación. El PDF específico de la Asignación 3 sigue sin estar disponible para cotejo directo.
