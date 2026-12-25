using Bunit;
using Timekeeper.UI.Pages;
using Timekeeper.UI.Services;

namespace Timekeeper.UI.Tests;

public sealed class ExportCancelTests : AppContextBase
{
    [Fact]
    public async Task The_service_returns_the_name_only_if_the_file_was_handed_over()
    {
        var exporter = Get<ExportService>();

        Assert.Equal("timekeeper_2026-12-24_2026-12-24.csv", await exporter.ExportAsync(Today, Today, ExportFormat.Csv));

        Platform.OnSaveFile = () => false;
        Assert.Null(await exporter.ExportAsync(Today, Today, ExportFormat.Csv));
    }

    [Fact]
    public void A_cancelled_export_shows_neither_success_nor_an_error()
    {
        var page = Render<ExportPage>();
        page.Find("form").Submit();
        page.WaitForElement(".success");

        var asked = false;
        Platform.OnSaveFile = () =>
        {
            asked = true;
            return false;
        };
        page.Find("form").Submit();

        // The message of the first export must not remain either.
        page.WaitForAssertion(() => Assert.True(asked && !page.Find("button[type=submit]").HasAttribute("disabled")));
        Assert.Empty(page.FindAll(".success"));
        Assert.Empty(page.FindAll(".error"));
    }

    [Fact]
    public void A_failed_export_shows_an_error()
    {
        Platform.OnSaveFile = () => throw new InvalidOperationException("The file cannot be saved.");
        var page = Render<ExportPage>();

        page.Find("form").Submit();

        page.WaitForElement(".error");
        Assert.Empty(page.FindAll(".success"));
    }

    [Fact]
    public void A_cancelled_pdf_of_the_month_shows_neither_success_nor_an_error()
    {
        var asked = false;
        Platform.OnSaveFile = () =>
        {
            asked = true;
            return false;
        };
        var page = Render<MonthPage>(p => p.Add(x => x.DateText, "2026-11-10"));

        page.WaitForElement(".export-pdf").Click();

        page.WaitForAssertion(() => Assert.True(asked && !page.Find(".export-pdf").HasAttribute("disabled")));
        Assert.Null(Get<ToastService>().Current);
        Assert.Empty(page.FindAll(".error"));
    }

    [Fact]
    public void A_failed_pdf_of_the_month_shows_an_error()
    {
        Platform.OnSaveFile = () => throw new InvalidOperationException("The file cannot be saved.");
        var page = Render<MonthPage>(p => p.Add(x => x.DateText, "2026-11-10"));

        page.WaitForElement(".export-pdf").Click();

        page.WaitForElement(".error");
        Assert.Null(Get<ToastService>().Current);
    }
}
