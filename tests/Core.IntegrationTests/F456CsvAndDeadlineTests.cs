using S2S.Core.Business.Disputes;
using S2S.Core.Business.Reports;

namespace Core.IntegrationTests;

public sealed class F456CsvAndDeadlineTests
{
    [Theory]
    [InlineData("=WEBSERVICE(\"bad\")", "\"'=WEBSERVICE(\"\"bad\"\")\"")]
    [InlineData("  +SUM(1,2)", "\"'  +SUM(1,2)\"")]
    [InlineData("@evil", "\"'@evil\"")]
    [InlineData("a,\"b\"\r\nc", "\"a,\"\"b\"\"\r\nc\"")]
    public void CsvEscapesFormulaQuotesCommaAndNewline(string input, string expected) => Assert.Equal(expected, ReportCsv.Cell(input));

    [Fact]
    public void DeadlineSkipsWeekendsAndConfiguredLocalHolidays()
    {
        var friday = new DateTime(2026, 10, 30, 10, 0, 0, DateTimeKind.Utc);
        Assert.Equal(new DateTime(2026, 11, 4, 10, 0, 0, DateTimeKind.Utc), DisputeBusiness.BusinessDeadline(friday, 3));
        Assert.Equal(new DateTime(2026, 11, 5, 10, 0, 0, DateTimeKind.Utc), DisputeBusiness.BusinessDeadline(friday, 3, holidays: ["2026-11-02"]));
    }
}
