using LazyForza.Seasonal;
using LazyForza.SeasonalPreview;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LazyForza.SeasonalPreview.Tests;

[TestClass]
public sealed class SeasonalUnitsTests
{
    [DataTestMethod]
    [DataRow("128.0 mph", SeasonalUnitSystem.Metric, "206.0 km/h")]
    [DataRow("112.0 mph", SeasonalUnitSystem.Metric, "180.2 km/h")]
    [DataRow("1,312.3 ft", SeasonalUnitSystem.Metric, "400.0 m")]
    [DataRow("698.8 feet", SeasonalUnitSystem.Metric, "213.0 m")]
    [DataRow("1,312.3 ft", SeasonalUnitSystem.Imperial, "1,312.3 ft")]
    [DataRow("100 km/h", SeasonalUnitSystem.Imperial, "62.1 mph")]
    [DataRow("100 m", SeasonalUnitSystem.Imperial, "328.1 ft")]
    [DataRow("10 miles", SeasonalUnitSystem.Metric, "16.1 km")]
    [DataRow("10 mi", SeasonalUnitSystem.Imperial, "10.0 mi")]
    public void ConvertsOfficialQuantities(string source, SeasonalUnitSystem units, string expected) => Assert.AreEqual(expected, SeasonalUnits.FormatTarget(source, units));

    [DataTestMethod]
    [DataRow("1:17.000")]
    [DataRow("110,000 分")]
    [DataRow("M12S Warthog CST · A级")]
    [DataRow("150,000 CR")]
    public void LeavesUnrelatedNumbersUnchanged(string source)
    {
        Assert.AreEqual(source, SeasonalUnits.FormatTarget(source, SeasonalUnitSystem.Metric));
        Assert.AreEqual(source, SeasonalUnits.FormatTarget(source, SeasonalUnitSystem.Imperial));
    }

    [TestMethod]
    public void UsesSourceInsteadOfRoundedTranslation()
    {
        const string official = "Jump 1,312.3 ft";
        Assert.AreEqual("跳跃400.0 m", SeasonalUnits.FormatRequirement("跳跃400米", official, SeasonalUnitSystem.Metric));
        Assert.AreEqual("跳跃1,312.3 ft", SeasonalUnits.FormatRequirement("跳跃400米", official, SeasonalUnitSystem.Imperial));
        Assert.AreEqual("行驶10.0 mi", SeasonalUnits.FormatRequirement("行驶16.1公里", "Drive 10 miles", SeasonalUnitSystem.Imperial));
        Assert.AreEqual("目标206.0 km/h", SeasonalUnits.FormatRequirement("目标128.0英里/小时", "128.0 mph", SeasonalUnitSystem.Metric));
    }

    [TestMethod]
    public void PersistsUnitsAndFallsBackForInvalidSettings()
    {
        var path = Path.Combine(Path.GetTempPath(), "lazyforza-units-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var settings = new SeasonalUnitPreferences(path);
            Assert.AreEqual(SeasonalUnitSystem.Metric, settings.Read());
            settings.Save(SeasonalUnitSystem.Imperial);
            Assert.AreEqual(SeasonalUnitSystem.Imperial, new SeasonalUnitPreferences(path).Read());
            settings.Save(SeasonalUnitSystem.Metric);
            Assert.AreEqual(SeasonalUnitSystem.Metric, new SeasonalUnitPreferences(path).Read());
            File.WriteAllText(path, "{\"Units\":\"Unknown\"}");
            Assert.AreEqual(SeasonalUnitSystem.Metric, settings.Read());
            File.WriteAllText(path, "{");
            Assert.AreEqual(SeasonalUnitSystem.Metric, settings.Read());
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
}
