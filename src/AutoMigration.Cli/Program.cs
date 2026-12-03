using System.CommandLine;
using AutoMigration.Core.Execution;
using AutoMigration.Core.Models;

namespace AutoMigration.Cli;

public static class Program
{
    public static int Main(string[] args)
    {
        var rootCommand = new RootCommand("AutoMigration - Standalone SQL-First Database Migrator (.NET 10)");

        rootCommand.Subcommands.Add(BuildValidateCommand());
        rootCommand.Subcommands.Add(BuildStatusCommand());
        rootCommand.Subcommands.Add(BuildMigrateCommand());

        return rootCommand.Parse(args).Invoke();
    }

    private static Command BuildValidateCommand()
    {
        var scriptsPathOpt = CreateScriptsPathOption();
        var targetVersionOpt = new Option<string?>("--target-version")
        {
            Description = "Optional target version upper bound (e.g., V001)"
        };

        var cmd = new Command("validate", "Validate SQL script naming, ordering, and checksums")
        {
            scriptsPathOpt,
            targetVersionOpt
        };

        cmd.SetAction(parseResult =>
        {
            var scriptsPath = parseResult.GetValue(scriptsPathOpt)!;
            var targetVersion = parseResult.GetValue(targetVersionOpt);

            var runner = new MigrationRunner();
            var result = runner.ValidateScripts(scriptsPath, targetVersion);

            if (!result.IsValid)
            {
                Console.Error.WriteLine("[VALIDATE FAILED]");
                foreach (var err in result.Errors)
                {
                    Console.Error.WriteLine($"  - {err}");
                }
                return 1;
            }

            Console.WriteLine($"[VALIDATE OK] Discovered {result.Scripts.Count} valid script(s) in '{scriptsPath}':");
            foreach (var script in result.Scripts)
            {
                Console.WriteLine($"  [{script.ScriptType,-10}] {script.ScriptName} (sha256:{script.Sha256Checksum[..12]})");
            }
            return 0;
        });

        return cmd;
    }

    private static Command BuildStatusCommand()
    {
        var providerOpt = CreateProviderOption();
        var connectionOpt = CreateConnectionOption();
        var scriptsPathOpt = CreateScriptsPathOption();

        var cmd = new Command("status", "Show applied and pending migration scripts against target database")
        {
            providerOpt,
            connectionOpt,
            scriptsPathOpt
        };

        cmd.SetAction(parseResult =>
        {
            var provider = parseResult.GetValue(providerOpt);
            var connection = ResolveConnectionString(parseResult.GetValue(connectionOpt), provider);
            var scriptsPath = parseResult.GetValue(scriptsPathOpt)!;

            if (string.IsNullOrWhiteSpace(connection))
            {
                Console.Error.WriteLine("Connection string is required via --connection or AUTOMIGRATION_CONNECTION_STRING.");
                return 1;
            }

            var runner = new MigrationRunner();
            var status = runner.GetStatus(new MigrationOptions(provider, connection, scriptsPath));

            if (!status.Success)
            {
                Console.Error.WriteLine("[STATUS ERROR]");
                foreach (var err in status.Errors)
                {
                    Console.Error.WriteLine($"  - {err}");
                }
                return 1;
            }

            Console.WriteLine($"Provider: {provider} | Applied: {status.AppliedScripts.Count} | Pending: {status.PendingScripts.Count}");
            foreach (var applied in status.AppliedScripts)
            {
                Console.WriteLine($"  [APPLIED] {applied.ScriptName} ({applied.ChecksumSha256[..12]}) at {applied.AppliedAtUtc:u}");
            }
            foreach (var pending in status.PendingScripts)
            {
                Console.WriteLine($"  [PENDING] {pending.ScriptName} ({pending.Sha256Checksum[..12]})");
            }
            return 0;
        });

        return cmd;
    }

    private static Command BuildMigrateCommand()
    {
        var providerOpt = CreateProviderOption();
        var connectionOpt = CreateConnectionOption();
        var scriptsPathOpt = CreateScriptsPathOption();
        var targetVersionOpt = new Option<string?>("--target-version")
        {
            Description = "Migrate up to and including a specific version (e.g., V001)"
        };
        var appliedByOpt = new Option<string?>("--applied-by")
        {
            Description = "Actor identifier recorded in schema_migration_history"
        };

        var cmd = new Command("migrate", "Execute pending versioned and changed repeatable migrations")
        {
            providerOpt,
            connectionOpt,
            scriptsPathOpt,
            targetVersionOpt,
            appliedByOpt
        };

        cmd.SetAction(parseResult =>
        {
            var provider = parseResult.GetValue(providerOpt);
            var connection = ResolveConnectionString(parseResult.GetValue(connectionOpt), provider);
            var scriptsPath = parseResult.GetValue(scriptsPathOpt)!;
            var targetVersion = parseResult.GetValue(targetVersionOpt);
            var appliedBy = parseResult.GetValue(appliedByOpt);

            if (string.IsNullOrWhiteSpace(connection))
            {
                Console.Error.WriteLine("Connection string is required via --connection or AUTOMIGRATION_CONNECTION_STRING.");
                return 1;
            }

            var runner = new MigrationRunner();
            var result = runner.Migrate(new MigrationOptions(provider, connection, scriptsPath, targetVersion, appliedBy));

            if (!result.Success)
            {
                Console.Error.WriteLine("[MIGRATE FAILED]");
                foreach (var err in result.Errors)
                {
                    Console.Error.WriteLine($"  - {err}");
                }
                return 1;
            }

            Console.WriteLine($"[MIGRATE OK] Executed {result.ExecutedScripts.Count} script(s).");
            foreach (var script in result.ExecutedScripts)
            {
                Console.WriteLine($"  + {script}");
            }
            return 0;
        });

        return cmd;
    }

    private static Option<DatabaseProvider> CreateProviderOption() => new("--provider")
    {
        Description = "Target database provider (postgres | oracle)",
        Required = true
    };

    private static Option<string?> CreateConnectionOption() => new("--connection")
    {
        Description = "Database connection string (falls back to AUTOMIGRATION_CONNECTION_STRING env var)"
    };

    private static Option<string> CreateScriptsPathOption() => new("--scripts-path")
    {
        Description = "Path to provider migration scripts directory (e.g., ./migrations/postgres)",
        Required = true
    };

    private static string? ResolveConnectionString(string? explicitConn, DatabaseProvider provider)
    {
        if (!string.IsNullOrWhiteSpace(explicitConn))
        {
            return explicitConn;
        }

        return Environment.GetEnvironmentVariable("AUTOMIGRATION_CONNECTION_STRING")
            ?? Environment.GetEnvironmentVariable($"AUTOMIGRATION_{provider.ToString().ToUpperInvariant()}_CONNECTION_STRING");
    }
}
