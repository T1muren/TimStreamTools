namespace TimStreamTools.Models;

public sealed record DbdCatalogEntry(string Name, string IconFile);

public sealed class DbdCatalog
{
    public string Version { get; set; } = "bundled";
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<DbdCatalogEntry> Killers { get; set; } = [];
    public List<DbdCatalogEntry> Survivors { get; set; } = [];
    public List<DbdCatalogEntry> KillerPerks { get; set; } = [];
    public List<DbdCatalogEntry> SurvivorPerks { get; set; } = [];
}
