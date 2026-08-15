using System.Security.Principal;

namespace HardcoreRollback.Tests.TestSupport;

public static class TestHelpers
{
    /// <summary>True when the current process token is elevated (Administrator / backup privilege).</summary>
    public static bool IsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }
}
