# Bitácora de la Asignación 4

## A4-01 · Resoluciones de solicitudes de permiso

El encargo cubrió RF-AUD-01 y RF-AUD-02. Partió de `asignacion-3`
(`cfcbaa848943d2c9fcebf4677dddd105cb89a3ce`). La revisión y la autorización
posterior del usuario permitieron confirmar únicamente los 10 archivos de
A4-01 en `feature/asignacion-4-resoluciones`
(`d24737fc9b463a198399960afec25bf38ed51390`).

La migración `20261130014620_HistorialAuditoriaResoluciones` creó el historial.
La resolución y sus efectos comparten transacción. El bloqueo de actualización
permite confirmar a un solo administrador cuando dos leen la misma solicitud
pendiente. En LocalDB estricto hubo 5 pruebas nuevas aprobadas y 844 en la
suite completa, con 0 fallidas y 0 omitidas en ambas corridas. Los TRX y
`A4-01-evidencia.txt` se conservaron en `TestResults/A4/`.

## A4-02 · Documentos, administración y restablecimientos

El encargo cubrió RF-AUD-03, RF-AUD-04 y RF-AUD-05 con los campos de
RF-AUD-01. Incluyó RF-DOC-06, RF-CA-08, RF-CA-13 y RF-CA-20. Se leyeron
`AGENTS.md` y `requerimientos-core.md`. La búsqueda en el espacio de trabajo
solo encontró el PDF de requisitos del Core y no una rúbrica de la
Asignación 4.

`feature/asignacion-4-eventos` depende del commit local de A4-01
`d24737fc9b463a198399960afec25bf38ed51390`, con la migración del historial
verificada en ese árbol. `main` seguía en la base de la Asignación 3 cuando
se creó la rama de A4-02. La entrega de A4-02 queda sin commit para revisión.

### Resultado

- Las subidas registran ausencia previa y metadatos. Las eliminaciones
  registran el cambio lógico y usan la misma hora UTC de la fila. Si falla
  la auditoría de una subida, se revierte la fila y se retira el archivo
  mediante la compensación del almacén.
- Los cambios administrativos registran al actor de la sesión y al
  usuario afectado. La transacción de SQL Server bloquea la fila antes de
  aplicar la operación y recarga las copias que EF ya tenía en seguimiento.
  Las peticiones sin cambio efectivo mantienen su respuesta y dejan el
  historial intacto.
- RF-CA-13 quedó implementado con `RestablecimientoForzadoPendiente`,
  agregado con la migración `20261130022503_RestablecimientoForzadoPendiente`.
  La confirmación administrativa bloquea el uso de la contraseña anterior,
  invalida sesiones, emite el código, encola el correo y guarda la auditoría
  en una transacción. El bloqueo opera aunque el mensaje siga pendiente.
  El login y el cambio voluntario usan el mismo bloqueo de fila para
  coordinarse con el restablecimiento y la desactivación.
- El canje del código confirma en una transacción el reemplazo de la
  credencial, el consumo del código, la invalidación de sesiones y la
  auditoría. Si había un forzado pendiente, el canje registra
  origen administrativo y actor usuario, incluso cuando este renovó el
  código. Cada instantánea de credencial contiene solo origen y estado.

### Correcciones durante la sesión

La primera compilación señaló con CS7036 que `CambioEstadoTests` todavía
construía el servicio de restablecimiento sin el repositorio de sesiones.
Se conectó el repositorio de la propia prueba. La compilación de la prueba
nueva de cambio voluntario señaló con CS0117 el uso de `Cambiada`; se
corrigió al miembro existente `Cambiado`. La ejecución filtrada posterior
compiló y ejecutó los 13 casos nuevos.

### Revisión antes del commit

La revisión detectó que el canje aceptaba la contraseña vigente, lo que
permitía recuperar el acceso con la misma contraseña tras un forzado.
La corrección compara la propuesta con el hash vigente dentro de la
transacción, después de validar el código y antes de efectuar cambios.
Cuando coincide, la API devuelve HTTP 400. Las pruebas de recuperación
propia y forzada consultan otro contexto para comprobar que el código sigue
sin consumir, los intentos, el estado pendiente y el historial se conservan,
y el mismo código permite completar el cambio. Después del canje, el inicio
de sesión rechaza la contraseña anterior y acepta la nueva.

### Evidencia reproducible

Las pruebas nuevas verifican las instantáneas exactas, el actor, el estado
después de recargar desde SQL Server y la fecha UTC. Los casos de reversión
observan las escrituras de negocio ya ejecutadas en la transacción antes del
fallo inducido en `HistorialAuditoria` y consultan después con otro contexto.

```powershell
$env:REQUIERE_PERSISTENCIA = '1'
dotnet test SistemaDeReservas/SistemaDeReservas.sln --filter "FullyQualifiedName~AuditoriaEventosPersistenciaTests" --results-directory TestResults/A4 --logger "trx;LogFileName=A4-02-nuevas.trx"
dotnet test SistemaDeReservas/SistemaDeReservas.sln --results-directory TestResults/A4 --logger "trx;LogFileName=A4-02-suite.trx"
Get-FileHash TestResults/A4/A4-02-*.trx -Algorithm SHA256
git diff --check
```

| TRX en `TestResults/A4/` | Aprobadas | Fallidas | Omitidas | Persistencia | SHA-256 |
|---|---:|---:|---:|---:|---|
| `A4-02-nuevas.trx` | 13 | 0 | 0 | 13 | `C0A48488A4F9F3DAD7E33A23A6680222044CFC1DC74158F22B6A0CD54EFDB1E3` |
| `A4-02-suite.trx` | 857 | 0 | 0 | 73 | `D72B9BD461EAAD09271F0C0CB643B63485422193F2F59A4485FC27571E62031F` |

`git diff --check` pasó. Los TRX y el manifiesto `A4-02-evidencia.txt`
quedaron como evidencia local.

Para el cierre quedan la consulta administrativa con filtros, la verificación
de inmutabilidad y la etiqueta final.
