using System.CommandLine;
using System.Text;
using LocalRag.Application;
using LocalRag.Infrastructure.Backup;
using Microsoft.Extensions.DependencyInjection;

internal static class BackupCommands
{
    public static IEnumerable<Command> Create(IServiceProvider services, Func<Func<Task<int>>, Task<int>> run)
    {
        var target = new Argument<string?>("file") { Description = "The new backup file. By default it goes into ~/LocalRag backups.", Arity = ArgumentArity.ZeroOrOne };
        var check = new Option<string?>("--check") { Description = "Read an existing backup and test that it is complete and undamaged" };
        var backup = new Command("backup", "Save the whole library in one encrypted file. The app can stay open.") { target, check };
        backup.SetAction((r, ct) => run(async () =>
        {
            var library = services.GetRequiredService<LibraryBackup>();
            if (r.GetValue(check) is { } existing)
            {
                Describe("Complete and undamaged", await library.CheckAsync(existing, ReadPassword("Password of the backup: "), ct));
                return 0;
            }
            var path = r.GetValue(target) ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "LocalRag backups", $"localrag-{DateTime.Now:yyyy-MM-dd-HHmmss}.lrbackup");
            if (Directory.Exists(path)) path = Path.Combine(path, $"localrag-{DateTime.Now:yyyy-MM-dd-HHmmss}.lrbackup");
            Console.Error.WriteLine($"Choose a password of at least {LibraryBackup.MinPasswordLength} characters. Without it, nobody can open the backup, and it cannot be reset.");
            var password = ReadPassword("New password: ");
            if (password.Length < LibraryBackup.MinPasswordLength) throw new RagException("backup_password_short");
            if (!Console.IsInputRedirected && ReadPassword("Again: ") != password) { Console.Error.WriteLine("Error: the two passwords are different."); return 1; }
            var info = await library.CreateAsync(path, password, ct);
            Describe("Saved and checked", info);
            Console.WriteLine($"{Path.GetFullPath(path)} ({new FileInfo(path).Length / 1_000_000.0:F1} MB)");
            return 0;
        }));

        var source = new Argument<string>("file") { Description = "A backup file" };
        var restore = new Command("restore", "Replace the library with a backup. The current library is kept next to it.") { source };
        restore.SetAction((r, ct) => run(async () =>
        {
            var result = await services.GetRequiredService<LibraryBackup>().RestoreAsync(r.GetValue(source)!, ReadPassword("Password of the backup: "), ct);
            Describe("Restored", result.Info);
            foreach (var name in result.NoLongerFollowed) Console.WriteLine($"Collection \"{name}\" no longer follows its folder, because files are missing there. Following it would remove those documents again.");
            if (result.Previous is not null) Console.WriteLine($"The library from before is in {result.Previous}. Delete that folder when you no longer need it.");
            Console.WriteLine("The search index is rebuilt in the background. './rag report' shows the progress.");
            return 0;
        }));
        return [backup, restore];
    }

    private static void Describe(string what, BackupInfo info) =>
        Console.WriteLine($"{what}: {info.Documents} documents, {info.Passages} passages, {info.Conversations} conversations, from {info.CreatedAt.ToLocalTime():yyyy-MM-dd HH:mm}.");

    /// <summary>Never shown and never taken from the command line, where other programs could see it. Scripts can send it as the first input line.</summary>
    private static string ReadPassword(string prompt)
    {
        if (Console.IsInputRedirected) return Console.ReadLine() ?? "";
        Console.Error.Write(prompt);
        var text = new StringBuilder();
        while (Console.ReadKey(intercept: true) is { Key: not ConsoleKey.Enter } key)
        {
            if (key.Key == ConsoleKey.Backspace) { if (text.Length > 0) text.Length--; }
            else if (!char.IsControl(key.KeyChar)) text.Append(key.KeyChar);
        }
        Console.Error.WriteLine();
        return text.ToString();
    }
}
