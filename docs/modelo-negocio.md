# Modelo de reservas para RF-NEG-01

```mermaid
erDiagram
    Usuario ||--o{ Reserva : solicita
    Espacio ||--o{ Reserva : recibe
    TipoEspacio ||--o{ Espacio : clasifica
    Ubicacion ||--o{ Espacio : localiza
```

Cada reserva requiere un usuario y un espacio. Cada espacio requiere un tipo
y una ubicación. Las tres nuevas claves foráneas se indexan y SQL Server
impide eliminar un espacio, tipo o ubicación referenciados. Los nombres de
catálogo tienen un índice único por tabla y heredan la intercalación de la
base, igual que la columna histórica `Reservas.Espacio`.

## Creación y compatibilidad

`POST /api/reservas` conserva el cuerpo `{ espacio, fecha, horaInicio, horaFin }`.
El servicio aplica `Trim` y `ToUpperInvariant` al texto de entrada. El
repositorio resuelve la identidad de catálogo aplicando `TRIM(UPPER(...))`
en SQL Server y compara el nombre con la intercalación de la base. Si el
espacio no existe, lo da de alta con tipo y ubicación **Sin especificar**.
Esos valores indican que el alta por nombre carece de clasificación y de
ubicación conocidas. La ubicación del catálogo es independiente de la
configuración que usa la evaluación climática.

`Reserva.EspacioId` identifica el espacio persistido. `Reserva.Espacio`
conserva el texto de la reserva para sus respuestas y como fuente del
agrupamiento vigente en los reportes. El texto original puede diferir en
forma del nombre de catálogo. Ambos se vinculan al crear o migrar con la
normalización SQL indicada. El catálogo carece de operaciones de renombrado
y traslado. Una transición de estado no recalcula el nombre ni el vínculo.

## Transacción y concurrencia

La creación mantiene el bloqueo de aplicación por fecha y el predicado
vigente de solapamiento sobre el texto. Evalúa la disponibilidad antes de
dar de alta un espacio. Si el espacio falta, toma un bloqueo de actualización
en la fila del tipo **Sin especificar** hasta el fin de la transacción y
repite la búsqueda. Este bloqueo coordina las altas incluso entre fechas
distintas y nombres equivalentes según la intercalación de SQL Server.
Los espacios ya existentes se reutilizan sin tomar ese segundo bloqueo.

El alta del espacio y la inserción de la reserva se confirman juntas. Un
fallo al insertar la reserva revierte ambas escrituras. El conflicto de
horario sigue devolviendo 409 y un fallo al adquirir el bloqueo de aplicación
por fecha sigue devolviendo 503.

## Migración de bases anteriores

`20261201163112_AddModeloNegocioReservas` crea las tablas y los valores
**Sin especificar**, agrega `Reservas.EspacioId` anulable y crea un espacio por
nombre distinto según `TRIM(UPPER(Espacio))` y la intercalación de la base.
Después completa los vínculos, exige el identificador e instala la clave
foránea. Conserva las columnas históricas, incluidos los horarios con
precisión de 100 ns. Al revertir la migración se retiran los vínculos y
el catálogo. El esquema anterior sigue teniendo el texto de cada reserva.

Las pruebas de persistencia crean bases `Reservas_Tests_*` y las migran desde
cero. La prueba `Migrar_DesdeEsquemaAnterior_PreservaValoresYCompletaRelaciones`
coloca una base de prueba en el esquema anterior, inserta reservas con
variantes de nombre y horarios fraccionarios y aplica la nueva migración.
Consulta el [README](../README.md) para ejecutar la suite estricta.

La verificación de RF-NEG-01 del 1 de diciembre de 2026 ejecutó la suite
completa con `REQUIERE_PERSISTENCIA=1` y SQL Server LocalDB. Aprobó 873
pruebas, incluidas 83 de persistencia, con cero fallidas y cero omitidas.
