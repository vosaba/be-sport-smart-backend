using System.Globalization;
using System.Net;
using Bss.Core.Engine.Services.MeasureValues;
using Bss.Infrastructure.Errors.Abstractions;
using Bss.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.Tests.Engine;

/// <summary>
/// Follow-ups from B1 (validation B1-4): number measures accept only finite numbers, read with the invariant culture.
/// Before: double.TryParse with the server's culture accepted "NaN" (which passes min and max), "Infinity" and
/// "1e400" (read as Infinity).
/// </summary>
[Collection(AppCollection.Name)]
public class MeasureNumberTests(BssAppFactory factory)
{
    private IMeasureValueService Service => factory.Services.GetRequiredService<IMeasureValueService>();

    [Theory]
    [InlineData("NaN")]
    [InlineData("nan")]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    [InlineData("∞")]
    [InlineData("1e400")]
    [InlineData("-1e400")]
    [InlineData("1,500")]
    [InlineData("150,5")]
    [InlineData("0x10")]
    [InlineData("12abc")]
    public void Non_finite_and_malformed_numbers_are_refused(string value)
    {
        var error = Should.Throw<OperationException>(() => Service
            .GetValidMeasureValues(new Dictionary<string, string> { [TestCatalogue.Height] = value })
            .ToList());

        error.ErrorCode.ShouldBe(OperationErrorCodes.InvalidRequest);
    }

    [Theory]
    [InlineData("150", 150)]
    [InlineData("150.5", 150.5)]
    [InlineData(" 151 ", 151)]
    [InlineData("1.5e2", 150)]
    [InlineData("+160.0", 160)]
    public void Finite_numbers_in_range_are_accepted(string value, double expected)
    {
        var values = Service.GetValidMeasureValues(new Dictionary<string, string> { [TestCatalogue.Height] = value }).ToList();

        values.Single().Name.ShouldBe(TestCatalogue.Height);
        MeasureNumber.TryParse(values.Single().Value, out var parsed).ShouldBeTrue();
        parsed.ShouldBe(expected);
    }

    [Fact]
    public void Out_of_range_numbers_are_still_refused()
    {
        Should.Throw<OperationException>(() => Service
            .GetValidMeasureValues(new Dictionary<string, string> { [TestCatalogue.Height] = "250.01" })
            .ToList());
        Should.Throw<OperationException>(() => Service
            .GetValidMeasureValues(new Dictionary<string, string> { [TestCatalogue.Height] = "49.99" })
            .ToList());
    }

    [SkippableFact]
    public void A_comma_culture_on_the_server_does_not_change_how_numbers_are_read()
    {
        CultureInfo german;
        try
        {
            german = CultureInfo.GetCultureInfo("de-DE");
        }
        catch (CultureNotFoundException)
        {
            Skip.If(true, "This runtime has no de-DE culture (invariant globalization).");
            return;
        }

        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = german;

            Service.GetValidMeasureValues(new Dictionary<string, string> { [TestCatalogue.Height] = "150.5" }).Count().ShouldBe(1);
            Should.Throw<OperationException>(() => Service
                .GetValidMeasureValues(new Dictionary<string, string> { [TestCatalogue.Height] = "150,5" })
                .ToList());
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public async Task Stateless_evaluation_answers_400_for_NaN()
    {
        var client = factory.CreateHttpsClient();

        using var response = await client.CallAsync("core/evaluateComputations", new
        {
            type = "Sport",
            measureValues = new Dictionary<string, string> { [TestCatalogue.Height] = "NaN", [TestCatalogue.Age] = "10" },
        });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }
}
