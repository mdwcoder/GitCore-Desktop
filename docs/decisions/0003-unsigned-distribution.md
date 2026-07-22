# ADR 0003: Releases are unsigned

Initial releases intentionally do not require Windows code-signing certificates, Apple Developer ID/notarization or Linux package signatures. Release automation still produces SHA-256 checksums and documents SmartScreen, Gatekeeper and checksum verification.

Absence of signing credentials must never block producing a release artifact.
