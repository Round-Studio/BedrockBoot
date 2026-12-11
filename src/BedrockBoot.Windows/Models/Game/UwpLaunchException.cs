namespace BedrockBoot.Windows.Models.Game;

public sealed class UwpLaunchException(Exception innerException)
    : Exception(FormatDetails(innerException), innerException)
{
    public bool IsUnpackagedVersionConflict { get; } = IsMatch(innerException);

    private static string FormatDetails(Exception exception)
    {
        var details = new List<string>();
        for (Exception? current = exception; current != null; current = current.InnerException)
        {
            var detail = $"0x{current.HResult:X8}: {current.Message}";
            if (!details.Contains(detail))
                details.Add(detail);
        }

        return string.Join(Environment.NewLine, details);
    }

    private static bool IsMatch(Exception exception)
    {
        for (Exception? current = exception; current != null; current = current.InnerException)
        {
            var message = current.Message;
            if (message.Contains("already installed an unpackaged version of this app", StringComparison.OrdinalIgnoreCase) ||
                message.Contains("已安装此应用的未打包版本", StringComparison.Ordinal) ||
                message.Contains("已安裝此應用程式的未封裝版本", StringComparison.Ordinal) ||
                message.Contains("未封裝的版本無法取代此版本", StringComparison.Ordinal) ||
                message.Contains("未打包的版本无法替换此版本", StringComparison.Ordinal) ||
                message.Contains("An unpackaged version cannot replace this", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
