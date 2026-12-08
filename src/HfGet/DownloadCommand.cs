using Spectre.Console;
using Spectre.Console.Cli;
using System.Text.RegularExpressions;

internal partial class DownloadCommand : AsyncCommand<DownloadSettings>
{
    [GeneratedRegex(
        @"^(?<base>.+)-(?<index>\d+)-of-(?<count>\d+)\.gguf$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex SplitFilePattern();

    public override async Task<int> ExecuteAsync(
        CommandContext context,
        DownloadSettings settings,
        CancellationToken cancellationToken)
    {
        var (repo, variant) = Utils.ParseModel(settings.Model);

        Directory.CreateDirectory(settings.TargetDir);

        using var client = Utils.CreateHttpClient(settings.Token);

        var files = await Utils.GetRepoFiles(client, repo);

        var matchingFiles = files
            .Where(f => f.Name.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) &&
                !f.Name.Contains("mmproj", StringComparison.OrdinalIgnoreCase) &&
                f.Name.Contains(variant, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => f.Name[..Math.Max(0, f.Name.LastIndexOf('/'))]
                .Split('/')
                .Any(part => part.Equals(variant, StringComparison.OrdinalIgnoreCase)));

        var modelFile = matchingFiles.FirstOrDefault(f =>
        {
            var match = SplitFilePattern().Match(f.Name);
            return !match.Success ||
                (int.TryParse(match.Groups["index"].Value, out var index) && index == 1);
        });

        var mmprojFile = files.FirstOrDefault(f =>
            f.Name.Contains("mmproj", StringComparison.OrdinalIgnoreCase));

        if (modelFile == null)
        {
            AnsiConsole.MarkupLine("[red]Model file not found[/]");
            return -1;
        }

        var modelFiles = new List<RepoFile>();
        var splitMatch = SplitFilePattern().Match(modelFile.Name);
        if (splitMatch.Success &&
            int.TryParse(splitMatch.Groups["index"].Value, out var shardIndex) && shardIndex == 1 &&
            int.TryParse(splitMatch.Groups["count"].Value, out var shardCount) && shardCount > 1)
        {
            var baseName = splitMatch.Groups["base"].Value;
            var countText = splitMatch.Groups["count"].Value;
            var indexWidth = splitMatch.Groups["index"].Value.Length;

            for (var index = 1; index <= shardCount; index++)
            {
                var shardNumber = index.ToString("D" + indexWidth);
                var shardName = $"{baseName}-{shardNumber}-of-{countText}.gguf";
                var shard = files.FirstOrDefault(f =>
                    f.Name.Equals(shardName, StringComparison.OrdinalIgnoreCase));

                if (shard == null)
                {
                    AnsiConsole.MarkupLine($"[red]Missing GGUF shard: {Markup.Escape(shardName)}[/]");
                    return -1;
                }

                modelFiles.Add(shard);
            }
        }
        else
        {
            modelFiles.Add(modelFile);
        }

        var downloads = modelFiles.Select(f => new DownloadItem(repo, f.Name)).ToList();

        if (mmprojFile != null)
            downloads.Add(new(repo, mmprojFile.Name));

        // Determine the actual target directory
        string actualTargetDir = settings.TargetDir;
        if (settings.Folder)
        {
            // Sanitize the model name to create a folder name
            // Replace invalid characters with _
            var sanitizedName = repo.Replace("/", "_").Replace(":", "_")
                .Replace("\\", "_").Replace("/", "_");
            actualTargetDir = Path.Combine(settings.TargetDir, sanitizedName);
            Directory.CreateDirectory(actualTargetDir);
        }

        await DownloadManager.Run(
            downloads,
            actualTargetDir,
            client,
            settings.Threads,
            settings.Overwrite);

        var modelPath = Path.Combine(actualTargetDir, Path.GetFileName(modelFile.Name));
        var mmprojPath = mmprojFile == null
            ? null
            : Path.Combine(actualTargetDir, Path.GetFileName(mmprojFile.Name));

        PrintLlamaCommand(modelPath, mmprojPath);

        return 0;
    }

    static void PrintLlamaCommand(string modelPath, string? mmprojPath)
    {
        var cmd = $".\\llama-server.exe -m \"{modelPath}\"";

        if (!string.IsNullOrWhiteSpace(mmprojPath))
        {
            cmd += $" -mm \"{mmprojPath}\"";
        }

        AnsiConsole.MarkupLine("\n[green]Run command:[/]");
        AnsiConsole.MarkupLine($"[white]{cmd}[/]");
        AnsiConsole.WriteLine();
    }
}
