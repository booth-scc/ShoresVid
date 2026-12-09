# Clean-room C# implementation rather than an Apache-2.0 fork

`churchfront-video` is Apache-2.0, so forking is legal, but it is SwiftUI on macOS 14, and SwiftUI does not exist on Windows. Its ATEM and VISCA code is a good reference for behaviour but a mechanical rewrite in any case, and its value — the framing controller — is arithmetic that ports almost verbatim. We treat the reference app as a specification and acceptance test, and implement fresh in C#/.NET 10 with Avalonia in a new `booth-scc` repository.

## Considered Options

- **Fork and translate file by file.** Rejected: the UI is a rebuild either way, and a Swift-to-C# translation of a binary protocol parser keeps the original's bugs while discarding its tests.
- **Port Swift to Swift-for-Windows.** Rejected: no SwiftUI, and the surrounding frameworks (Network, Vision, AppKit, CoreVideo) have no Windows equivalents.

## Consequences

- `LICENSE` and `NOTICE` obligations do not attach to our code, but the upstream project, the Figtree font and the NDI runtime must still be credited in our own `NOTICE`.
- The Churchfront name, logo and bundle ID must not be used.
- Behavioural parity with the reference app becomes a testable acceptance criterion rather than an inherited implementation.
