using Linked;
using Xunit;

namespace Linked.IntegrationTests;

/// <summary>
/// Hardware-in-the-loop checks at the public A2dpEndpointLocator.TryFind seam.
/// Prerequisites: a bonded iPhone A2DP Sink is connected through PhoneAudio and
/// Windows "Listen to this device" is disabled for its hidden capture endpoint.
/// </summary>
public sealed class A2dpEndpointLocatorTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task Finds_hidden_iphone_capture_endpoint_when_the_listen_marker_is_absent()
    {
        var iphones = await DeviceCatalog.FindBondedIphonesAsync(null);
        var iphone = iphones.FirstOrDefault();
        Assert.True(iphone is not null, "No bonded iPhone A2DP Sink endpoint was found.");

        var endpoint = A2dpEndpointLocator.TryFind(iphone.A2dpDeviceId, out var diagnostic);

        Assert.True(
            endpoint is not null,
            $"Expected the hidden iPhone capture endpoint. Diagnostic: {diagnostic}");
        Assert.Contains("A2DP SNK", endpoint.CaptureName);
        Assert.True(
            endpoint.RenderEndpointName == "(registry)",
            $"This test requires Windows Listen to be disabled so that the locator must use its registry fallback. " +
            $"Render path: '{endpoint.RenderEndpointName}'. Diagnostic: {diagnostic}");
    }
}
