# ADR 0005: Native AOT remains a release gate

## Status

Accepted.

## Context

GitCore Desktop keeps reflection and runtime-generation dependencies controlled so Native AOT can be evaluated. SQLite payloads and external JSON manifests use source-generated `System.Text.Json` metadata.

The Linux Native AOT probe run after that conversion still fails because `MainWindow.axaml` uses Avalonia reflection bindings. Avalonia reports trim/AOT diagnostics for those bindings and recommends compiled bindings.

## Decision

Release artifacts remain self-contained managed .NET publications. Native AOT is not enabled in release scripts until every view that participates in the application startup path has compiled bindings and the target RID builds and passes smoke tests without trim or AOT diagnostics.

## Consequences

The product does not claim Native AOT compatibility today. The source-generated JSON contexts preserve progress toward that goal and avoid reintroducing dynamic JSON serialization into the AOT path.
