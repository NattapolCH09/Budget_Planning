namespace Budget.Tips.Application.Abstractions;

public interface IConsolExcelGenerator
{
    byte[] Generate(ConsolReportData data);
}
