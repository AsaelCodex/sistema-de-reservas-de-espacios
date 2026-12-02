"""Prueba RD-03 en una copia de fuentes y una base LocalDB aisladas."""

import datetime
import json
import os
from pathlib import Path
import re
import shutil
import socket
import subprocess
import tempfile
import time
import urllib.error
import urllib.request
import uuid


ROOT = Path(__file__).resolve().parents[1]
PROJECT = ROOT / "SistemaDeReservas/SistemaDeReservas.CoreHost/SistemaDeReservas.CoreHost.csproj"


def preparar_copia():
    carpeta = ROOT / "TestResults/CierreFinalBackend"
    carpeta.mkdir(parents=True, exist_ok=True)
    copia = Path(tempfile.mkdtemp(prefix="core-independiente-", dir=carpeta))
    resultado = subprocess.check_output(
        ["dotnet", "msbuild", str(PROJECT), "-getItem:Compile,ProjectReference"],
        encoding="utf-8",
    )
    items = json.loads(resultado)["Items"]
    assert not items["ProjectReference"]
    fuentes = [Path(item["FullPath"]) for item in items["Compile"]]
    for fuente in [PROJECT, *fuentes]:
        relativa = fuente.relative_to(ROOT)
        assert not {"Reservations", "Reservas", "Clima", "Weather"}.intersection(relativa.parts)
        assert fuente == PROJECT or ("Reserva" not in fuente.stem and "Weather" not in fuente.stem)
        destino = copia / relativa
        destino.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(fuente, destino)

    proyecto = copia / PROJECT.relative_to(ROOT)
    salida = copia / "publicacion"
    subprocess.run(["dotnet", "build", str(proyecto), "-o", str(salida)], check=True)
    dll = salida / "SistemaDeReservas.CoreHost.dll"
    for simbolo in (b"IReservaRepository", b"ReservasController", b"ClienteWeatherApi",
                    b"ReservasPorEspacioService", b"AddModeloNegocioReservas"):
        assert simbolo not in dll.read_bytes(), simbolo
    assert list(salida.glob("SistemaDeReservas.*.dll")) == [dll]
    print(f"Copia aislada: {len(fuentes)} fuentes y un único ensamblado de la aplicación.", flush=True)
    return copia, proyecto, dll


def recorrido(base, correo_admin, clave, salida_correo):
    def http(metodo, ruta, estado, datos=None, token=None, tipo="application/json"):
        cabeceras = {"Content-Type": tipo}
        if token:
            cabeceras["Authorization"] = "Bearer " + token
        cuerpo = datos if isinstance(datos, bytes) else (
            json.dumps(datos).encode() if datos is not None else None
        )
        try:
            respuesta = urllib.request.urlopen(
                urllib.request.Request(base + ruta, cuerpo, cabeceras, method=metodo), timeout=10
            )
        except urllib.error.HTTPError as error:
            respuesta = error
        with respuesta:
            contenido = respuesta.read()
            assert respuesta.status == estado, (metodo, ruta.split("?")[0], estado, respuesta.status)
            print(metodo, ruta.split("?")[0], estado, flush=True)
            if contenido and "json" in respuesta.headers.get_content_type():
                return json.loads(contenido)
            return contenido

    def login(correo):
        return http("POST", "/api/sesiones", 201, {"correo": correo, "contraseña": clave})["token"]

    for _ in range(60):
        try:
            admin = login(correo_admin)
            break
        except (OSError, AssertionError):
            time.sleep(1)
    else:
        raise AssertionError("El Core independiente no atendió por HTTP.")

    correo = "usuario@core.invalid"
    http("POST", "/api/usuarios", 201, {"nombre": "Core Usuario", "correo": correo, "contraseña": clave})
    for _ in range(30):
        for archivo in salida_correo.glob("*.eml"):
            coincidencia = re.search(rb"activar\?token=([\w-]+)", archivo.read_bytes())
            if coincidencia:
                break
        else:
            time.sleep(1)
            continue
        break
    else:
        raise AssertionError("El worker no entregó el correo de activación.")
    http("GET", "/activar?token=" + coincidencia[1].decode(), 200)
    usuario = login(correo)
    http("GET", "/api/usuarios/yo", 200, token=usuario)
    http("GET", "/api/usuarios", 403, token=usuario)

    solicitud = http("POST", "/api/solicitudes-permisos", 201, {"permiso": "CrearReserva"}, usuario)
    assert solicitud["estado"] == "Pendiente"
    assert any(n["tipo"] == "SolicitudPermisoCreada" for n in http("GET", "/api/notificaciones", 200, token=admin))
    aprobada = http("PUT", f"/api/solicitudes-permisos/{solicitud['id']}/aprobar", 200, token=admin)
    assert aprobada["estado"] == "Aplicada"
    notificacion = next(n for n in http("GET", "/api/notificaciones", 200, token=usuario)
                        if n["tipo"] == "SolicitudPermisoAprobada")
    assert http("PUT", f"/api/notificaciones/{notificacion['id']}/leida", 200, token=usuario)["leida"]
    cola = http("GET", "/api/correos", 200, token=admin)
    assert any(c["destinatario"] == correo and c["estado"] == "Enviado" for c in cola)

    limite = uuid.uuid4().hex
    archivo = b"prueba de almacenamiento del Core"
    formulario = (
        f'--{limite}\r\nContent-Disposition: form-data; name="archivo"; filename="core.txt"\r\n'
        "Content-Type: text/plain\r\n\r\n"
    ).encode() + archivo + f"\r\n--{limite}--\r\n".encode()
    documento = http("POST", "/api/documentos", 201, formulario, usuario, f"multipart/form-data; boundary={limite}")
    ruta_documento = f"/api/documentos/{documento['id']}"
    assert http("GET", ruta_documento + "/contenido", 200, token=usuario) == archivo
    http("DELETE", ruta_documento, 204, token=usuario)
    assert http("GET", "/api/documentos", 200, token=usuario) == []

    dia = datetime.datetime.now(datetime.timezone.utc).date().isoformat()
    reporte = http("GET", f"/api/reportes/solicitudes-por-estado?desde={dia}&hasta={dia}", 200, token=admin)
    assert reporte["total"] == 1 and reporte["grupos"] == [{"estado": "Aplicada", "cantidad": 1}]
    http("GET", "/api/auditoria", 403, token=usuario)
    auditoria = http("GET", "/api/auditoria", 200, token=admin)
    assert {r["entidadId"] for r in auditoria} >= {documento["id"], solicitud["id"]}
    resolucion = next(r for r in auditoria if r["entidadId"] == solicitud["id"])
    assert resolucion["fechaUtc"].endswith("Z")
    assert notificacion["fechaCreacion"].rstrip("Z") == resolucion["fechaUtc"].rstrip("Z")
    http("GET", "/api/reservas/mias", 404, token=usuario)
    http("GET", "/api/reportes/reservas-por-espacio", 404, token=admin)
    http("DELETE", "/api/sesiones", 200, token=usuario)
    http("GET", "/api/usuarios/yo", 401, token=usuario)


def main():
    copia, proyecto, dll = preparar_copia()
    with socket.socket() as socket_local:
        socket_local.bind(("127.0.0.1", 0))
        puerto = socket_local.getsockname()[1]
    base = f"http://127.0.0.1:{puerto}"
    clave = "Aa1!" + uuid.uuid4().hex
    correo = "administrador@core.invalid"
    correo_salida = copia / "correo-salida"
    env = dict(os.environ)
    env.update(
        DB_CONNECTION_STRING=(
            "Server=(localdb)\\MSSQLLocalDB;Database=Reservas_CoreHost_QA_" + uuid.uuid4().hex
            + ";Trusted_Connection=True;TrustServerCertificate=True"
        ),
        ASPNETCORE_ENVIRONMENT="Production",
        ASPNETCORE_URLS=base,
        App__PublicBaseUrl=base,
        App__RedirigirHttps="false",
        App__DirectorioCorreos=str(correo_salida),
        Documentos__DirectorioAlmacenamiento=str(copia / "documentos"),
        InicializacionBaseDatos__Habilitada="true",
        AdministradorInicial__Habilitado="true",
        AdministradorInicial__Nombre="Administrador Core",
        AdministradorInicial__Correo=correo,
        AdministradorInicial__Contrasena=clave,
        Correo__IntervaloSegundos="1",
    )
    env = {k: v for k, v in env.items() if not k.lower().startswith("correosmtp__")}
    with subprocess.Popen(["dotnet", str(dll)], cwd=proyecto.parent, env=env,
                          stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL) as proceso:
        try:
            recorrido(base, correo, clave, correo_salida)
        finally:
            proceso.terminate()
            proceso.wait(timeout=15)
            for archivo in correo_salida.glob("*.eml"):
                archivo.unlink()

    print("RD-03: arranque, migración y piezas del Core verificados sin reservas.", flush=True)


if __name__ == "__main__":
    main()
