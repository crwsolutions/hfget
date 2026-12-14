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

        using var client = Utils.CreateHttpClient(settings.Token);

        var files = await Utils.GetRepoFiles(client, repo);

        List<RepoFile> downloads;

        if (settings.Select)
        {
            // -s: pick any files from the repository; the variant is ignored.
            if (files.Count == 0)
            {
                AnsiConsole.MarkupLine("[yellow]The repository has no files.[/]");
                return -1;
            }

            var selected = AnsiConsole.Prompt(
                new MultiSelectionPrompt<RepoFile>()
                    .Title("Select the files to download ([grey]space[/] toggles, [grey]enter[/] confirms):")
                    .PageSize(15)
                    .NotRequired()
                    .AddCancelResult([])
                    .AddChoices(files)
                    .UseConverter(DescribeFile));

            if (selected.Count == 0)
            {
                AnsiConsole.MarkupLine("[yellow]No files selected, nothing to download.[/]");
                return 0;
            }

            downloads = selected.ToList();
        }
        else
        {
            var matchingFiles = files
                .Where(f => Utils.IsModelFile(f.Name) &&
                    !Utils.IsMmprojFile(f.Name) &&
                    f.Name.Contains(variant, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => f.Name[..Math.Max(0, f.Name.LastIndexOf('/'))]
                    .Split('/')
                    .Any(part => part.Equals(variant, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            var candidates = DistinctModels(matchingFiles);

            RepoFile? modelFile;
            if (candidates.Count == 0)
                modelFile = null;
            else if (variant.Length == 0 && candidates.Count > 1)
                modelFile = AnsiConsole.Prompt(
                    new SelectionPrompt<RepoFile>()
                        .Title("Choose the model file to download:")
                        .PageSize(15)
                        .AddChoices(candidates)
                        .UseConverter(DescribeFile));
            else
                modelFile = candidates.FirstOrDefault(f =>
                {
                    var match = SplitFilePattern().Match(f.Name);
                    return !match.Success ||
                        (int.TryParse(match.Groups["index"].Value, out var index) && index == 1);
                });

            if (modelFile == null)
            {
                AnsiConsole.MarkupLine($"[red]Model file not found for '{Markup.Escape(settings.Model)}'.[/]");
                PrintModelFiles(files);
                return -1;
            }

            var modelFiles = CollectModelFiles(files, modelFile);
            if (modelFiles == null)
                return -1;

            downloads = modelFiles;

            // A Basalt pack bundles its vision tower, so mmproj only applies to GGUF models.
            var mmprojFile = Utils.IsBasaltFile(modelFile.Name)
                ? null
                : files.FirstOrDefault(f => Utils.IsMmprojFile(f.Name));

            if (mmprojFile != null)
                downloads.Add(mmprojFile);
        }

        // Determine the actual target directory
        string actualTargetDir = settings.TargetDir;
        if (settings.Folder)
        {
            // Sanitize the model name to create a folder name
            // Replace invalid characters with _
            var sanitizedName = repo.Replace("/", "_").Replace(":", "_")
                .Replace("\\", "_").Replace("/", "_");
            actualTargetDir = Path.Combine(settings.TargetDir, sanitizedName);
        }
        Directory.CreateDirectory(actualTargetDir);

        await DownloadManager.Run(
            downloads.Select(f => new DownloadItem(repo, f.Name)).ToList(),
            actualTargetDir,
            client,
            settings.Threads,
            settings.Overwrite);

        PrintRunCommand(downloads, actualTargetDir);

        return 0;
    }

    // Collapse split shard sets into a single representative so the
    // variant picker offers models, not individual shards.
    static List<RepoFile> DistinctModels(List<RepoFile> files)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<RepoFile>();

        foreach (var f in files)
        {
            var match = SplitFilePattern().Match(f.Name);
            var directory = f.Name[..Math.Max(0, f.Name.LastIndexOf('/'))];
            var key = match.Success
                ? $"{directory}/{match.Groups["base"].Value}-of-{match.Groups["count"].Value}"
                : $"{directory}/{f.Name}";

            if (seen.Add(key))
                result.Add(f);
        }

        return result;
    }

    // Expand a (possibly split) model file into every shard of its set.
    static List<RepoFile>? CollectModelFiles(List<RepoFile> files, RepoFile modelFile)
    {
        var splitMatch = SplitFilePattern().Match(modelFile.Name);
        if (splitMatch.Success &&
            int.TryParse(splitMatch.Groups["index"].Value, out var shardIndex) && shardIndex == 1 &&
            int.TryParse(splitMatch.Groups["count"].Value, out var shardCount) && shardCount > 1)
        {
            var baseName = splitMatch.Groups["base"].Value;
            var countText = splitMatch.Groups["count"].Value;
            var indexWidth = splitMatch.Groups["index"].Value.Length;

            var shards = new List<RepoFile>();

            for (var index = 1; index <= shardCount; index++)
            {
                var shardNumber = index.ToString("D" + indexWidth);
                var shardName = $"{baseName}-{shardNumber}-of-{countText}.gguf";
                var shard = files.FirstOrDefault(f =>
                    f.Name.Equals(shardName, StringComparison.OrdinalIgnoreCase));

                if (shard == null)
                {
                    AnsiConsole.MarkupLine($"[red]Missing GGUF shard: {Markup.Escape(shardName)}[/]");
                    return null;
                }

                shards.Add(shard);
            }

            return shards;
        }

        return new List<RepoFile> { modelFile };
    }

    static string DescribeFile(RepoFile f) =>
        $"{Markup.Escape(f.Name)} [grey]({Utils.FormatSize(f.Size)})[/]";

    static void PrintModelFiles(List<RepoFile> files)
    {
        var modelFiles = DistinctModels(files.Where(f =>
            Utils.IsModelFile(f.Name) && !Utils.IsMmprojFile(f.Name)).ToList());

        if (modelFiles.Count == 0)
            return;

        AnsiConsole.MarkupLine("Model files in this repository:");

        foreach (var f in modelFiles)
            AnsiConsole.MarkupLine($"  {DescribeFile(f)}");
    }

    static void PrintRunCommand(List<RepoFile> downloads, string targetDir)
    {
        var models = downloads.Where(f =>
            Utils.IsModelFile(f.Name) && !Utils.IsMmprojFile(f.Name)).ToList();

        var basaltModels = models.Where(f => Utils.IsBasaltFile(f.Name)).ToList();
        var ggufModels = models.Except(basaltModels).ToList();

        string? cmd = null;

        if (basaltModels.Count == 1 && ggufModels.Count == 0)
        {
            var modelPath = Path.Combine(targetDir, Path.GetFileName(basaltModels[0].Name));
            cmd = $"basalt serve \"{modelPath}\" --kv int8 --ple-io ram";
        }
        else if (ggufModels.Count > 0 && basaltModels.Count == 0)
        {
            var modelPath = Path.Combine(targetDir, Path.GetFileName(ggufModels[0].Name));
            cmd = $".\\llama-server.exe -m \"{modelPath}\"";

            var mmprojFile = downloads.FirstOrDefault(f => Utils.IsMmprojFile(f.Name));
            if (mmprojFile != null)
                cmd += $" -mm \"{Path.Combine(targetDir, Path.GetFileName(mmprojFile.Name))}\"";
        }

        if (cmd == null)
            return;

        AnsiConsole.MarkupLine("\n[green]Run command:[/]");
        AnsiConsole.MarkupLine($"[white]{cmd}[/]");
        AnsiConsole.WriteLine();
    }
}
