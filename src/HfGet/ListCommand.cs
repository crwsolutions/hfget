using Spectre.Console;
using Spectre.Console.Cli;

internal class ListCommand : AsyncCommand<ListSettings>
{

    public override async Task<int> ExecuteAsync(
        CommandContext context,
        ListSettings settings,
        CancellationToken cancellationToken)
    {
        var repo = settings.Model.Split(':')[0];

        using var client = Utils.CreateHttpClient(settings.Token);

        var files = await Utils.GetRepoFiles(client, repo);

        var table = new Table()
            .Border(TableBorder.Rounded)
            .AddColumn("Type")
            .AddColumn("Name")
            .AddColumn(new TableColumn("Size").RightAligned());

        foreach (var f in files)
        {
            var type =
                f.Name.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) ? "GGUF" :
                Utils.IsBasaltFile(f.Name) ? "basalt" :
                Utils.IsMmprojFile(f.Name) ? "mmproj" :
                "other";

            table.AddRow(type, f.Name, Utils.FormatSize(f.Size));
        }

        AnsiConsole.Write(table);

        return 0;
    }
}
