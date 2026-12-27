# PhoneAudio unit tests

These tests cover the pure, hardware-free parts of PhoneAudio:

- receiver-status mapping (engine/scan facts to state and user-facing copy);
- audio profile normalization (60–240 ms buffer, 20 ms step; auto/stable/low presets);
- `AppSettings` load/save normalization and defaults;
- the ViewModel audio controls and output-device list fields.

They do not need an iPhone, Windows audio devices, or the WebView shell. In particular,
the tests do not switch the Windows default output; that path is covered only for its
empty-device-id validation here.

Build into an isolated output directory so the running PhoneAudio instance does not lock
the project's normal `bin` output:

```powershell
dotnet test tests\Unit\ReceiverStatus.UnitTests.csproj -c Release `
  -o .dsh\runs\receiver-status-tests -a x64
```

The unit-test assembly can see the app's internal types through
`InternalsVisibleTo("ReceiverStatus.UnitTests")`.

The current suite has 82 tests. The test project and assembly keep the historical name
`ReceiverStatus.UnitTests` because the product assertion surface also includes audio
profile and output-device view models.
