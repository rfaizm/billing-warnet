namespace Warnet.Core;

/// <summary>A customer PC that has been paired with the server (TRD section 7.1).</summary>
public sealed class Pc
{
    public int Id { get; private set; }

    /// <summary>The number on the sticker, e.g. 7 = "PC 07". Unique.</summary>
    public int Number { get; private set; }

    public string MachineName { get; private set; }
    public string MacAddress { get; private set; }

    /// <summary>SHA-256 of the agent's secret token. The token itself is never stored.</summary>
    public string TokenHash { get; private set; }

    public Pc(int number, string machineName, string macAddress, string tokenHash)
    {
        Number = number;
        MachineName = machineName;
        MacAddress = macAddress;
        TokenHash = tokenHash;
    }
}
