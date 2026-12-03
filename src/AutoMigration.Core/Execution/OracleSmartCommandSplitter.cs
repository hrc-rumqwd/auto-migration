using System.Text;
using System.Text.RegularExpressions;
using DbUp.Oracle;

namespace AutoMigration.Core.Execution;

/// <summary>
/// Custom OracleConnectionManager that splits Oracle SQL scripts supporting both:
/// - Standard SQL/DDL statements terminated by ';' (trailing ';' stripped for ODP.NET)
/// - PL/SQL blocks (CREATE PROCEDURE/FUNCTION/PACKAGE/TRIGGER/TYPE, BEGIN, DECLARE) terminated by '/' on its own line
/// </summary>
#pragma warning disable CS0618 // Base single-arg constructor is used only to delegate connection management; splitting is overridden below.
public sealed partial class OracleSmartConnectionManager(string connectionString) : OracleConnectionManager(connectionString)
#pragma warning restore CS0618
{
    [GeneratedRegex(@"^\s*(CREATE\s+(OR\s+REPLACE\s+)?(EDITIONABLE\s+|NONEDITIONABLE\s+)?(PROCEDURE|FUNCTION|PACKAGE(\s+BODY)?|TRIGGER|TYPE(\s+BODY)?)\b|DECLARE\b|BEGIN\b)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex PlSqlStartRegex();

    public override IEnumerable<string> SplitScriptIntoCommands(string scriptContents)
    {
        var commands = new List<string>();
        var current = new StringBuilder();
        var inPlSql = false;
        var hasNonCommentContent = false;
        var inSingleQuote = false;
        var inBlockComment = false;

        var lines = scriptContents.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

        foreach (var rawLine in lines)
        {
            var trimmed = rawLine.Trim();

            // '/' on its own line terminates the current command/PL-SQL block
            if (!inSingleQuote && !inBlockComment && trimmed == "/")
            {
                var cmdText = current.ToString().Trim();
                if (ContainsExecutableSql(cmdText))
                {
                    commands.Add(cmdText);
                }
                current.Clear();
                inPlSql = false;
                hasNonCommentContent = false;
                continue;
            }

            if (!inPlSql && !hasNonCommentContent && !inBlockComment &&
                !string.IsNullOrWhiteSpace(trimmed) &&
                !trimmed.StartsWith("--", StringComparison.Ordinal) &&
                !trimmed.StartsWith("/*", StringComparison.Ordinal))
            {
                if (PlSqlStartRegex().IsMatch(trimmed))
                {
                    inPlSql = true;
                }
                hasNonCommentContent = true;
            }

            if (inPlSql)
            {
                current.AppendLine(rawLine);
                continue;
            }

            // Standard SQL/DDL mode: split on ';' outside quotes and comments
            var inLineComment = false;
            for (var i = 0; i < rawLine.Length; i++)
            {
                var ch = rawLine[i];
                var next = i + 1 < rawLine.Length ? rawLine[i + 1] : '\0';

                if (inLineComment)
                {
                    current.Append(ch);
                    continue;
                }

                if (inBlockComment)
                {
                    current.Append(ch);
                    if (ch == '*' && next == '/')
                    {
                        current.Append(next);
                        i++;
                        inBlockComment = false;
                    }
                    continue;
                }

                if (!inSingleQuote && ch == '-' && next == '-')
                {
                    inLineComment = true;
                    current.Append(ch);
                    continue;
                }

                if (!inSingleQuote && ch == '/' && next == '*')
                {
                    inBlockComment = true;
                    current.Append(ch);
                    current.Append(next);
                    i++;
                    continue;
                }

                if (ch == '\'')
                {
                    inSingleQuote = !inSingleQuote;
                    current.Append(ch);
                    continue;
                }

                if (!inSingleQuote && ch == ';')
                {
                    var cmdText = current.ToString().Trim();
                    if (ContainsExecutableSql(cmdText))
                    {
                        commands.Add(cmdText);
                    }
                    current.Clear();
                    hasNonCommentContent = false;
                    continue;
                }

                current.Append(ch);
            }

            if (current.Length > 0)
            {
                current.AppendLine();
            }
        }

        var remaining = current.ToString().Trim();
        if (ContainsExecutableSql(remaining))
        {
            commands.Add(remaining);
        }

        return commands;
    }

    private static bool ContainsExecutableSql(string sql)
    {
        if (string.IsNullOrWhiteSpace(sql))
        {
            return false;
        }

        var withoutBlockComments = Regex.Replace(sql, @"/\*[\s\S]*?\*/", string.Empty);
        var withoutComments = Regex.Replace(withoutBlockComments, @"--[^\n]*", string.Empty);
        return !string.IsNullOrWhiteSpace(withoutComments);
    }
}
