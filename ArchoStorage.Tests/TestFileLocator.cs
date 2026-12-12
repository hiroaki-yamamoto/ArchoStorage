namespace ArchoStorage.Tests
{
  internal static class TestFileLocator
  {
    public static string FindModFile(params string[] pathSegments)
    {
      if (pathSegments == null || pathSegments.Length == 0)
      {
        throw new ArgumentException(
          "At least one path segment must be provided.",
          nameof(pathSegments));
      }

      string relativePath = Path.Combine(pathSegments);
      var dir = new DirectoryInfo(AppContext.BaseDirectory);
      while (dir != null)
      {
        string candidate = Path.Combine(dir.FullName, relativePath);
        if (File.Exists(candidate))
        {
          return candidate;
        }

        dir = dir.Parent;
      }

      throw new FileNotFoundException($"Could not locate '{relativePath}' above '{AppContext.BaseDirectory}'.");
    }
  }
}
