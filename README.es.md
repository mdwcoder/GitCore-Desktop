[Español](README.es.md) | [English](README.en.md)

---

# GitCore Desktop

GitCore Desktop es un cliente Git de escritorio, rápido y multiplataforma, construido con .NET y Avalonia. Está pensado para revisar cambios e historial, comparar ramas, ejecutar operaciones Git seguras y gestionar identidades SSH independientes por repositorio.

## Estado

`v0.1.0-preview` está en desarrollo activo.

## Qué hace

- Abre y gestiona repositorios locales, con estado y `diff` en vivo.
- Revisa historial, ramas y commits con un visor de diferencias acotado y legible.
- Ejecuta operaciones Git seguras: stage, restore, commits, ramas, remotos y sincronización.
- Resuelve conflictos con un editor dedicado que valida rutas dentro del repositorio.
- Recupera repositorios desde estados intermedios sin perder trabajo.
- Gestiona identidades SSH independientes (Ed25519) por repositorio, sin tocar la configuración global de Git.
- Sugiere identidades automáticamente según host remoto, propietario, repositorio o ruta local, siempre requiriendo confirmación explícita.
- Enlaza con proveedores conocidos (GitHub, GitLab, Bitbucket, Gitea/Forgejo) para abrir su configuración de claves SSH.

## Stack

- .NET 10 (`global.json` fija el SDK exacto)
- Avalonia UI (multiplataforma: Windows, Linux, macOS)
- Git CLI como fuente de verdad (los comandos nunca se concatenan por shell)
- SQLite como caché regenerable, no como fuente de datos

## Origen del código

El código fuente es públicamente visible, pero este repositorio no incluye una licencia. No se otorga permiso explícito para modificar, redistribuir o crear trabajos derivados de este código.

## Seguridad y binarios sin firmar

Las releases se publican intencionalmente sin firmar. Verifica `SHA256SUMS` antes de ejecutar un binario descargado. Windows SmartScreen y macOS Gatekeeper pueden requerir una acción manual para abrir la aplicación; lee las notas de la release antes de omitir cualquier advertencia del sistema operativo.

GitCore Desktop nunca persiste claves, contraseñas, tokens ni URLs con credenciales, y no añade excepciones globales de `safe.directory` de forma automática.

## Desarrollo

Requiere el SDK de .NET indicado en `global.json`, Git 2.38 o superior y un entorno de escritorio compatible con Avalonia.

```bash
dotnet restore
dotnet build -c Release
dotnet test -c Release
```

## Releases

Cada push a `main` genera automáticamente una versión preliminar (`0.1.0-preview.<fecha>.<sha>`), la etiqueta, compila binarios autocontenidos para Linux, Windows y macOS, y publica una release en GitHub con `SHA256SUMS`:

| Plataforma | Formato |
| --- | --- |
| Linux (x64) | `.tar.gz` y `.deb` |
| Windows (x64) | `.zip` |
| macOS (x64 y arm64) | `.zip` (bundle `.app`) |

También se pueden publicar releases manuales empujando una etiqueta SemVer (`vX.Y.Z`).

## Estructura del proyecto

```text
GitCore Desktop/
  src/
    CoreUtils.GitCore.App/            punto de entrada (Avalonia)
    CoreUtils.GitCore.Application/    coordinación de operaciones
    CoreUtils.GitCore.Domain/         modelos de dominio
    CoreUtils.GitCore.Git/            integración con Git CLI
    CoreUtils.GitCore.Infrastructure/ SSH, rutas, servicios externos
    CoreUtils.GitCore.Providers/      resolución de proveedores remotos
    CoreUtils.GitCore.Storage/        caché SQLite
    CoreUtils.GitCore.UI/             vistas y controles
  tests/
  scripts/                           empaquetado por plataforma
  docs/                               arquitectura y decisiones de diseño
```

## Documentación

Ver [`docs/`](docs) para arquitectura, decisiones de diseño, operaciones Git, identidades SSH, almacenamiento/caché y la guía de usuario.
