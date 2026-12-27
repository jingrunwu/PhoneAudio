# Endpoint locator integration tests

These tests exercise the public `A2dpEndpointLocator.TryFind` seam against the real
Windows audio stack. This is a hardware-in-the-loop suite, not a CI suite.

## Prerequisites

- Windows x64.
- A bonded iPhone A2DP Sink is connected through PhoneAudio. The hidden capture
  endpoint must be active.
- Windows "Listen to this device" is disabled for the iPhone's hidden capture
  endpoint, so no streaming-loopback marker exists. The registry fallback must find
  the endpoint.

## Run

PhoneAudio must stay running while the test runs because it owns the iPhone A2DP
connection. Build the test and its project reference into an isolated output
directory so the running app's locked `bin` files are not overwritten:

```powershell
dotnet test tests\Integration\EndpointLocator.IntegrationTests.csproj -c Release `
  -o .dsh\runs\tdd-build -a x64 --filter "Category=Integration"
```

The Windows audio and capture endpoint must be available at test time; a test
failure prints the locator diagnostic (session counts, marker counts, and registry
fallback details).
