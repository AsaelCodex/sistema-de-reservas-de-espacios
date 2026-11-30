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

La consulta administrativa y la verificación de inmutabilidad corresponden
a A4-03. La etiqueta se decide después de revisar el cierre.

## A4-03 · Consulta administrativa e inmutabilidad

La rama local `feature/asignacion-4-consulta` parte del commit
`45e92d33d503cfb6d13c99ba308223223dadf3d3` (A4-02), cuyo padre
`d24737fc9b463a198399960afec25bf38ed51390` corresponde a A4-01. Se
verificaron ambas migraciones en el árbol base. La referencia era de 857
pruebas aprobadas. El encargo de cierre cubre RF-AUD-06, RF-AUD-07, RD-06,
RD-07 y RD-11.

### Resultado

- `GET /api/auditoria` usa el filtro de autorización administrativa. Los
  filtros opcionales son `usuarioId`, `entidad`, `desde` y `hasta`.
  La consulta aplica los filtros en SQL Server y devuelve los ocho campos
  del historial, con fecha descendente e ID ascendente para resolver empates.
- Las fechas se interpretan como calendario UTC. La prueba incluye el
  último tick de marzo y excluye exactamente las 00:00 UTC de abril.
- La revisión de los accesos a `HistorialAuditoria` encontró dos puntos de
  alta, en resoluciones y en `TransaccionOperaciones`, y el nuevo repositorio
  de lectura sin seguimiento. El endpoint responde 405 a POST, PUT, PATCH y
  DELETE. `AppDbContext` rechaza estados `Modified` y `Deleted` del historial
  al guardar, en las variantes síncrona y asíncrona. La prueba vuelve a leer
  la fila por HTTP y desde otro contexto, y compara todos sus campos.

### Registro de aplicación y commit de Git

Se usó un registro real devuelto por la API Docker al subir
`acta-a403.txt` y el commit real de A4-02 que incorporó esa operación.

| Campo | Registro de la aplicación | Commit de Git |
|---|---|---|
| Autor / actor | `usuarioId=7bd95e1a-e471-446d-a33d-b2581109cb3e`, cuenta administradora autenticada de prueba | Autor y confirmador `Asael` |
| Acción / mensaje | `accion=SubirDocumento` | `feat(auditoria): registra eventos de documentos, usuarios y credenciales` |
| Fecha | `fechaUtc=2026-11-30T03:22:18.3557628Z`, momento de la subida | Autoría y confirmación `2026-11-29T23:02:50-04:00`, equivalente a `2026-11-30T03:02:50Z` |
| Identificador de registro | `id=c3eaf011-6567-4fdb-91e0-7aeb176c8622` | SHA `45e92d33d503cfb6d13c99ba308223223dadf3d3` |
| Entidad afectada | `tipoEntidad=Documento`, `entidadId=e282178b-91f2-4660-99c4-4f4e0debda3a` | Árbol del repositorio. El diff de este commit abarca 48 archivos y el padre es `d24737fc9b463a198399960afec25bf38ed51390`. |
| Valor anterior / diff | `valorAnterior={"Existe":false}` representa la ausencia del documento | El diff de `SubirDocumentoService.cs` muestra que antes se llamaba directamente a `_documentos.GuardarAsync`. |
| Valor nuevo / diff | `valorNuevo={"Existe":true,"NombreOriginal":"acta-a403.txt","Tipo":"text/plain","TamanoBytes":28,"UsuarioId":"7bd95e1a-e471-446d-a33d-b2581109cb3e","Eliminado":false}` | El diff agrega `ParaDocumentoAsync` y el alta del historial con metadatos explícitos. El cambio completo registra 1 791 líneas añadidas y 247 retiradas. |

La fila enlaza una operación de negocio concreta con su actor, sus
metadatos y su estado en ejecución. Git conserva la estructura de
versiones, el padre, el árbol y los cambios de los archivos. El SHA
identifica una versión del código y el GUID identifica una ejecución
registrada por esa versión.

```powershell
git show -s --format='%H%n%an%n%aI%n%cn%n%cI%n%s' 45e92d3
git show --stat 45e92d3
git show 45e92d3 -- SistemaDeReservas/SistemaDeReservas.Business/Documentos/SubirDocumentoService.cs
```

### Correcciones durante la verificación

El primer clon se creó bajo la identidad del sandbox. Git rechazó
inspeccionarlo desde la identidad que ejecuta LocalDB por la diferencia de
propietario. Se creó un segundo clon con la misma identidad de principio a
fin y se copiaron únicamente los archivos de código y pruebas de A4-03
después de constatar que el clon estaba limpio.

El primer recorrido Docker alcanzó la API demasiado pronto tras
`up -d`. El puerto aceptó la conexión y la cerró antes de responder.
Se corrigió el recorrido para esperar también ante cierres tempranos de
conexión y se repitió el ciclo completo.

### Persistencia en Docker

Se construyó y arrancó el proyecto aislado `reservas-a403-45e92d3` con
`docker compose`, `.env.example` y una configuración local que publica
la API en el puerto 55173. Se subió el documento por HTTP y se consultó su
auditoría antes y después de `down` sin `-v` y `up -d --no-build`.
El volumen `reservas-a403-45e92d3_sqlserver-datos` siguió presente tras
retirar los contenedores. El ID del contenedor SQL Server cambió de
`be7f5d8a9ce9` a `171bc1b3dcd2`.

Ambas consultas devolvieron HTTP 200 y los ocho campos de la misma fila,
con JSON idéntico. `A4-03-docker-antes.json` y
`A4-03-docker-despues.json` comparten el SHA-256
`D57659E7B017CA161C92E157ABBDF29C4D01A090FCCDE27C7AA8FF358C855B34`.
El recorrido y el resumen de Docker están en `TestResults/A4/`. Al
terminar se detuvo la composición con los volúmenes conservados.


### Suite y evidencia

En LocalDB estricto se ejecutaron las cuatro pruebas nuevas en la rama y la
suite completa desde un clon local del SHA base. El clon estaba limpio y
sin artefactos de compilación. Se copiaron los ocho archivos de código
y pruebas de A4-03 para verificar la entrega antes del commit.

```powershell
$env:REQUIERE_PERSISTENCIA = '1'
dotnet test SistemaDeReservas/SistemaDeReservas.sln --filter "FullyQualifiedName~AuditoriaConsultaPersistenciaTests" --results-directory TestResults/A4 --logger "trx;LogFileName=A4-03-nuevas.trx"
dotnet test SistemaDeReservas/SistemaDeReservas.sln
git diff --check
```

En la corrida del clon se añadieron al comando de la suite el directorio de
resultados y `--logger "trx;LogFileName=A4-03-suite.trx"` para guardar la
evidencia fuera del clon.

| TRX en `TestResults/A4/` | Aprobadas | Fallidas | Omitidas | Persistencia | SHA-256 |
|---|---:|---:|---:|---:|---|
| `A4-03-nuevas.trx` | 4 | 0 | 0 | 4 | `512685C7AFB8BD819AE3D45FEF282706CF394FD35A42AB945A5619CC04A1880C` |
| `A4-03-suite.trx` | 861 | 0 | 0 | 77 | `EF6E323DBFD7CDFBB41AF08A867389162AFC7EF0744B5B99B85F5DD9AB0D1D66` |

La suite pasó de 857 a 861 casos aprobados. El manifiesto
`A4-03-evidencia.txt` y los detalles del clon y Docker están en
`TestResults/A4/`. A4-03 queda sin commit para revisión.
