using DotNetAzureHarness.RestCore.Sas;

namespace DotNetAzureHarness.RestCore.Tests;

// Expected values computed independently with Python (hmac, hashlib, urllib.parse.quote_plus), not with this library.
public class SasTests
{
    private const string Key = "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=";

    [Fact]
    public void Device_sas_matches_independent_vector()
    {
        var token = SharedAccessSignature.Create("myhub.azure-devices.net/devices/device1", Key, DateTimeOffset.FromUnixTimeSeconds(1767225600));
        Assert.Equal("SharedAccessSignature sr=myhub.azure-devices.net%2Fdevices%2Fdevice1&sig=TwUghanAXEIF%2BmW6OBQO5cbwr6%2Btg593DuIu4ZLIp0A%3D&se=1767225600", token);
    }

    [Fact]
    public void Service_sas_appends_the_policy_name()
    {
        var token = SharedAccessSignature.Create("myhub.azure-devices.net/devices/device1", Key, DateTimeOffset.FromUnixTimeSeconds(1767225600), "iothubowner");
        Assert.EndsWith("&se=1767225600&skn=iothubowner", token);
    }

    [Fact]
    public void Group_enrollment_device_key_matches_independent_vector() =>
        Assert.Equal("tl8PUn9H6f3KjVYYh38zGvl0JS3K+c/hF1CjxqgUbOo=", SharedAccessSignature.DeriveDeviceKey(Key, "robot-01"));
}
