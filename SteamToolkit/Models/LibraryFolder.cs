namespace SteamToolkit.Models;

public sealed record LibraryFolder(
    string Path,
    List<InstalledGame> Games)
{
    public long TotalSizeOnDisk => Games.Sum(g => g.SizeOnDisk);
    public int GameCount => Games.Count;
}
