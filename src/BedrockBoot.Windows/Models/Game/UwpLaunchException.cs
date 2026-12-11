namespace BedrockBoot.Windows.Models.Game;

public sealed class UwpLaunchException(Exception innerException)
    : Exception(FormatDetails(innerException), innerException)
{
    private const int PackageAlreadyExists = unchecked((int)0x80073CFB);

    public bool IsPackageAlreadyInstalled { get; } = HasPackageAlreadyExistsError(innerException);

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

    private static bool HasPackageAlreadyExistsError(Exception exception)
    {
        for (Exception? current = exception; current != null; current = current.InnerException)
        {
            if (current.HResult == PackageAlreadyExists)
                return true;
        }

        return false;
    }
}
