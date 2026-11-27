using System.Text.Json;

using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace StandaloneCompat.Tests;

[TestClass]
public sealed class SettingsCompatibilityTests
{
    [TestMethod]
    public void SettingsRoundTripPreservesConnectionOptions()
    {
        var settings = new MouseWithoutBordersSettings();
        settings.Properties.SecurityKey.Value = "simple-key";
        settings.Properties.DisableEncryption = true;
        settings.Properties.TCPPort.Value = 15100;

        string json = settings.ToSnapshotJson();
        var restored = JsonSerializer.Deserialize<MouseWithoutBordersSettings>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            IncludeFields = true,
        });

        Assert.IsNotNull(restored);
        Assert.AreEqual("simple-key", restored.Properties.SecurityKey.Value);
        Assert.IsTrue(restored.Properties.DisableEncryption);
        Assert.AreEqual(15100, restored.Properties.TCPPort.Value);
    }

    [TestMethod]
    public void StandaloneGpoDefaultsDoNotBlockFeatures()
    {
        Assert.AreEqual(
            PowerToys.GPOWrapper.GpoRuleConfigured.NotConfigured,
            PowerToys.GPOWrapper.GPOWrapper.GetConfiguredMouseWithoutBordersEnabledValue());
        Assert.AreEqual(
            PowerToys.GPOWrapper.GpoRuleConfigured.NotConfigured,
            PowerToys.GPOWrapper.GPOWrapper.GetConfiguredMwbClipboardSharingEnabledValue());
    }
}
