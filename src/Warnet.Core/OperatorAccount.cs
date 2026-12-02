namespace Warnet.Core;

/// <summary>Pilot: every operator has full access. The role exists so Admin can be split out later (PRD section 4).</summary>
public enum OperatorRole
{
    Operator,
    Admin,
}

/// <summary>
/// A staff member who logs in at the counter (PRD section 4, entity "Operator").
/// Called OperatorAccount because "Operator" is already the name of the Warnet.Operator project.
/// </summary>
public sealed class OperatorAccount
{
    public int Id { get; private set; }
    public string Name { get; private set; }

    /// <summary>Always stored in lower case, so "Budi" and "budi" are the same login.</summary>
    public string Username { get; private set; }

    public string PasswordHash { get; private set; }
    public OperatorRole Role { get; private set; }

    public OperatorAccount(string name, string username, string passwordHash, OperatorRole role)
    {
        Name = name;
        Username = username;
        PasswordHash = passwordHash;
        Role = role;
    }

    /// <summary>Used when the password hasher says the old hash should be upgraded.</summary>
    public void ReplacePasswordHash(string passwordHash) => PasswordHash = passwordHash;
}
