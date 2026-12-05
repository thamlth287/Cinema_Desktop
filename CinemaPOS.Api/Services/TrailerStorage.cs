namespace CinemaPOS.Api.Services;

public sealed record TrailerStorage(string DirectoryPath)
{
    public static TrailerStorage FromContentRoot(string contentRoot)
    {
        var sourceFromSolution = Path.Combine(contentRoot, "CinemaPOS.Data", "Trailer");
        if (Directory.Exists(sourceFromSolution)) return new TrailerStorage(sourceFromSolution);

        var source = Path.GetFullPath(Path.Combine(contentRoot, "..", "CinemaPOS.Data", "Trailer"));
        return new TrailerStorage(Directory.Exists(source) ? source : Path.Combine(AppContext.BaseDirectory, "Trailer"));
    }
}
