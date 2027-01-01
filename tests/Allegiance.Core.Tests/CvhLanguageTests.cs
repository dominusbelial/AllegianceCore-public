using System.Globalization;
using Allegiance.Core.Collision;

namespace Allegiance.Core.Tests;

/// <summary>A solid shape must be the same on every computer. Where a comma is the decimal sign, "5.41764043" was refused (French)
/// or read as 541764043 (German).</summary>
public class CvhLanguageTests
{
    private const string Shape = "5.41764043 1.5 2.25 3.125 1.00000000\n1\n4 12 0.5 -0.25 0.125\n"
        + "1.5 0 0 3\n1 2 3\n0 2.25 0 3\n0 2 3\n0 0 -3.125 3\n0 1 3\n-1.5 -0.5 0 3\n0 1 2\nwepemt1\n0.5 1.25 -2.75\n0 0 -1\n";

    [Theory]
    [InlineData("en-US")] [InlineData("de-DE")] [InlineData("fr-FR")] [InlineData("es-CO")] [InlineData("ru-RU")] [InlineData("sv-SE")]
    public void A_shape_is_the_same_in_every_language(string language)
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(language);
            Assert.Equal(5.41764043f, CvhReader.Parse(Shape).Radius);
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            string expected = System.Text.Json.JsonSerializer.Serialize(CvhReader.Parse(Shape), Fields);
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(language);
            Assert.Equal(expected, System.Text.Json.JsonSerializer.Serialize(CvhReader.Parse(Shape), Fields));
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    private static readonly System.Text.Json.JsonSerializerOptions Fields = new() { IncludeFields = true };
}
