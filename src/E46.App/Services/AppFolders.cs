namespace E46.App.Services;

/// <summary>Ablageorte der App (Dokumente\E46Toolkit\…).</summary>
public static class AppFolders
{
    /// <summary>Für Tests umlenkbar.</summary>
    public static string? RootOverride { get; set; }

    public static string Root
    {
        get
        {
            if (RootOverride is { } overridden)
            {
                return overridden;
            }

            var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (string.IsNullOrEmpty(documents))
            {
                documents = AppContext.BaseDirectory;
            }

            return Path.Combine(documents, "E46Toolkit");
        }
    }

    public static string Get(string name)
    {
        var path = Path.Combine(Root, name);
        Directory.CreateDirectory(path);
        return path;
    }
}
