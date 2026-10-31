using System.Linq;
using BuildingRegulationReview.Mcp.Json;
using BuildingRegulationReview.Mcp.Tools;
using Xunit;

namespace BuildingRegulationReview.Core.Tests.Mcp;

/// <summary>
/// The number builders a tool declares its ranges with. A range stated in the schema is what saves
/// an agent a call to find out it was out of range, so the bounds have to reach the JSON.
/// </summary>
public class JsonSchemaTests
{
    [Fact]
    public void ANumberCarriesItsRangeAndItsDefault()
    {
        var schema = JsonSchema.Number("文字高度", 0.5, 20, 2.5);

        Assert.Equal("number", schema["type"]!.AsString());
        Assert.Equal("文字高度", schema["description"]!.AsString());
        Assert.Equal(0.5, schema["minimum"]!.AsNumber());
        Assert.Equal(20, schema["maximum"]!.AsNumber());
        Assert.Equal(2.5, schema["default"]!.AsNumber());
    }

    [Fact]
    public void ANumberWithNoBoundsStatesNone()
    {
        var schema = JsonSchema.Number("隨便一個數字");

        Assert.False(schema.Contains("minimum"));
        Assert.False(schema.Contains("maximum"));
        Assert.False(schema.Contains("default"));
    }

    [Fact]
    public void ANullableNumberAcceptsNullAndStillCarriesBothBounds()
    {
        var schema = JsonSchema.NullableNumber("圖例寬度上限", 40, 2000);

        var kinds = schema["type"]!.AsArray();
        Assert.NotNull(kinds);
        Assert.Equal(new[] { "number", "null" }, kinds!.Select(value => value.AsString()));
        Assert.Equal(40, schema["minimum"]!.AsNumber());
        Assert.Equal(2000, schema["maximum"]!.AsNumber());
    }
}
