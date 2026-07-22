# Architecture

GitCore Desktop uses a layered .NET 10 architecture. Domain contains immutable Git concepts; Application contains use cases and ports; Git executes the official CLI; Storage persists a regenerable SQLite cache; Providers generate web links; UI is Avalonia MVVM; App is the composition root. Git remains the source of truth.
