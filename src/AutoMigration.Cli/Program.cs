using System.CommandLine;
using AutoMigration.Core.Drift;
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
        rootCommand.Subcommands.Add(BuildDriftCheckCommand());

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

    private static Command BuildDriftCheckCommand()
    {
        var providerOpt = CreateProviderOption();
        var targetConnOpt = new Option<string?>("--target-connection")
        {
            Description = "Target database connection string (falls back to AUTOMIGRATION_CONNECTION_STRING)"
        };
        var ephemeralConnOpt = new Option<string?>("--ephemeral-connection")
        {
            Description = "Ephemeral database connection string (falls back to AUTOMIGRATION_EPHEMERAL_CONNECTION_STRING)"
        };
        var scriptsPathOpt = CreateScriptsPathOption();
        var reportPathOpt = new Option<string?>("--report-path")
        {
            Description = "Optional file path to write drift report (.md or .json)"
        };

        var cmd = new Command("drift-check", "Detect schema drift between target database and ephemeral database built from Git")
        {
            providerOpt,
            targetConnOpt,
            ephemeralConnOpt,
            scriptsPathOpt,
            reportPathOpt
        };

        cmd.SetAction(parseResult =>
        {
            var provider = parseResult.GetValue(providerOpt);
            var targetConn = ResolveConnectionString(parseResult.GetValue(targetConnOpt), provider);
            var ephemeralConn = parseResult.GetValue(ephemeralConnOpt)
                ?? Environment.GetEnvironmentVariable("AUTOMIGRATION_EPHEMERAL_CONNECTION_STRING");
            var scriptsPath = parseResult.GetValue(scriptsPathOpt)!;
            var reportPath = parseResult.GetValue(reportPathOpt);

            if (string.IsNullOrWhiteSpace(targetConn))
            {
                Console.Error.WriteLine("Target connection string is required via --target-connection or AUTOMIGRATION_CONNECTION_STRING.");
                return 1;
            }

            if (string.IsNullOrWhiteSpace(ephemeralConn))
            {
                Console.Error.WriteLine("Ephemeral connection string is required via --ephemeral-connection or AUTOMIGRATION_EPHEMERAL_CONNECTION_STRING.");
                return 1;
            }

            var runner = new DriftCheckRunner();
            var result = runner.Run(new DriftCheckOptions(provider, targetConn, ephemeralConn, scriptsPath));

            if (!result.Success || result.Report is null)
            {
                Console.Error.WriteLine("[DRIFT CHECK ERROR]");
                foreach (var err in result.Errors)
                {
                    Console.Error.WriteLine($"  - {err}");
                }
                return 1;
            }

            Console.WriteLine(result.Report.FormatConsole());

            if (!string.IsNullOrWhiteSpace(reportPath))
            {
                var content = reportPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                    ? result.Report.FormatJson()
                    : result.Report.FormatMarkdown();
                var dir = Path.GetDirectoryName(Path.GetFullPath(reportPath));
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                File.WriteAllText(reportPath, content);
                Console.WriteLine($"Drift report written to '{reportPath}'.");
            }

            return result.Report.HasDrift ? 2 : 0;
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
