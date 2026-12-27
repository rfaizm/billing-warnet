namespace Warnet.Core;

// A staff member who works at the counter (e.g. Budi, Andi).
public sealed class Operator
{
    public int Id { get; private set; }
    public string Username { get; private set; } = "";     // used to log in, unique
    public string DisplayName { get; private set; } = "";  // shown on screen
    public string PasswordHash { get; private set; } = ""; // never the plain password
    public bool IsActive { get; private set; } = true;

    private Operator() { } // for EF Core

    // Alur 11 (Pengaturan → Operator): never deleted, only deactivated.
    public void SetPassword(string passwordHash) => PasswordHash = passwordHash;
    public void SetActive(bool active) => IsActive = active;

    public Operator(string username, string displayName, string passwordHash)
    {
        Username = username.Trim().ToLowerInvariant();
        DisplayName = displayName;
        PasswordHash = passwordHash;
    }
}
