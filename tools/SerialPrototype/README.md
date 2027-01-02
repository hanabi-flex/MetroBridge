The prototype of the built-in COM port became part of MetroBridge:

- the USB side (descriptors, requests, server): [src/MetroBridge.Core/GamePort](../../src/MetroBridge.Core/GamePort)
- its tests and the commands for the real driver: [GamePortTests.cs](../../tests/MetroBridge.Tests/GamePortTests.cs), [GamePortDiagnostic.cs](../../tests/MetroBridge.Tests/GamePortDiagnostic.cs)
- how it works and what was tested: [docs/DRIVERS.md](../../docs/DRIVERS.md)
