# Operator screen prototype

Throwaway Avalonia prototype for issue [#8](https://github.com/booth-scc/ShoresVid/issues/8). It is not
production code and is not referenced by the app.

```powershell
cd prototypes/operator-screen
dotnet build ShoresVid.Prototype.OperatorScreen.slnx
dotnet test tests/Core.Tests/ShoresVid.Prototype.OperatorScreen.Core.Tests.csproj
dotnet run --project src/App/ShoresVid.Prototype.OperatorScreen.App.csproj
```

Cameras are offline; every picture is a labelled placeholder, shots are in memory, and Follow is a
state machine with no perception behind it. What the window does, the volunteer test protocol, and
everything still unverified are in
[`docs/prototypes/operator-screen.md`](../../docs/prototypes/operator-screen.md).
