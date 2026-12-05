using System.Net;
using Bss.Tests.Infrastructure;
using Newtonsoft.Json.Linq;

namespace Bss.Tests.Engine;

/// <summary>
/// B1: measure values reach the formulas as data, never as script source.
/// <see cref="TestCatalogue.Nickname"/> is a text measure without an option list, so the evaluate command accepts
/// any text for it. Before B1 the engine pasted the text between quotes into the script it ran, so a crafted value
/// could break out of the string, run code (with .NET access through AllowClr) and change the formulas for every
/// later user.
/// </summary>
[Collection(AppCollection.Name)]
public class FormulaInjectionTests(BssAppFactory factory)
{
    public static TheoryData<string> DangerousTexts() => new()
    {
        "O'Brien",
        "back\\slash",
        "trailing backslash \\",
        "'});",
        "x' }); internal_context.metrics = {}; ({ 'y': '",
        "line one\nline two",
        "carriage\r\nreturn",
        "paragraph\u2029separator",
        "a' + 'b",
        "${1 + 1}`",
        "\"double quotes\"",
        "' + importNamespace('System').Environment.MachineName + '",
        "' + importNamespace('System.IO').File.ReadAllText('/etc/hostname') + '",
        "</script><script>alert(1)</script>",
        "emoji \ud83c\udfc3 and accents \u00e9\u00e8",
    };

    [Theory]
    [MemberData(nameof(DangerousTexts))]
    public async Task Text_value_reaches_the_formula_unchanged_as_a_string(string text)
    {
        var client = await SignedInClientAsync();

        var result = await EvaluateAsync(client, TestCatalogue.NicknameHashMetric, new() { [TestCatalogue.Nickname] = text });

        result.ShouldBe(TestCatalogue.TextHash(text), $"the formula didn't get the text {Show(text)} as it was sent");
    }

    [Fact]
    public async Task Text_value_cannot_use_dotnet_to_write_a_file()
    {
        var client = await SignedInClientAsync();
        var path = Path.Combine(Path.GetTempPath(), $"bss-b1-{Guid.NewGuid():N}.txt");
        var text = $"' + importNamespace('System.IO').File.WriteAllText('{path}', 'pwned') + '";

        try
        {
            var result = await EvaluateAsync(client, TestCatalogue.NicknameHashMetric, new() { [TestCatalogue.Nickname] = text });

            File.Exists(path).ShouldBeFalse("a measure value ran .NET code (System.IO.File) on the server");
            result.ShouldBe(TestCatalogue.TextHash(text));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Text_value_cannot_change_a_formula_for_later_requests()
    {
        var attacker = await SignedInClientAsync();
        var attack = "' + (internal_context.metrics.test_nickname_hash = () => 12345) + '";

        await EvaluateAsync(attacker, TestCatalogue.NicknameHashMetric, new() { [TestCatalogue.Nickname] = attack });

        var later = await SignedInClientAsync();
        var result = await EvaluateAsync(later, TestCatalogue.NicknameHashMetric, new() { [TestCatalogue.Nickname] = "Sam" });
        result.ShouldBe(TestCatalogue.TextHash("Sam"), "an earlier request's value replaced the formula");
    }

    [Fact]
    public async Task Each_measure_type_keeps_its_JS_type()
    {
        var client = await SignedInClientAsync();

        var result = await EvaluateAsync(client, TestCatalogue.MeasureTypesMetric, new()
        {
            [TestCatalogue.Age] = "10.5",
            [TestCatalogue.Coached] = "True",
            [TestCatalogue.Nickname] = "12",
        });

        // 1: age is a number, 2: coached is a boolean, 4: nickname is a string (even though it looks like a number).
        result.ShouldBe(7);
    }

    [Fact]
    public async Task Number_and_boolean_values_keep_their_values()
    {
        var client = await SignedInClientAsync();

        var results = await client.CallForJsonAsync("core/evaluateComputations", new
        {
            type = "Sport",
            measureValues = new Dictionary<string, string>
            {
                [TestCatalogue.Age] = "10.5",
                [TestCatalogue.Height] = "151.25",
                [TestCatalogue.Gender] = "Male",
            },
        });

        double ResultOf(string name) => (double)results!.Single(x => (string?)x["name"] == name)["result"]!;
        ResultOf(TestCatalogue.ReachSport).ShouldBe(161.75);
        ResultOf(TestCatalogue.SprintSport).ShouldBe(16.125);
    }

    private async Task<HttpClient> SignedInClientAsync()
    {
        var client = factory.CreateHttpsClient();
        await client.SignInAsNewParentAsync();
        return client;
    }

    /// <summary>Evaluates one metric and returns its result (NaN when the engine failed: the test then fails).</summary>
    private static async Task<double> EvaluateAsync(HttpClient client, string name, Dictionary<string, string> measureValues)
    {
        using var response = await client.CallAsync("core/evaluateComputation", new { name, measureValues });
        var body = await response.Content.ReadAsStringAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.OK, $"evaluating {name} answered: {body}");

        var result = JObject.Parse(body)["result"]!;
        return result.Type == JTokenType.String ? double.Parse((string)result!, System.Globalization.CultureInfo.InvariantCulture) : (double)result;
    }

    private static string Show(string text) => Newtonsoft.Json.JsonConvert.ToString(text);
}
