#!/usr/bin/env dotnet

// To update PCRE2, run this script:
//
// dotnet UpdatePcre2.cs -- [--zip path/to/pcre2.zip] [--version x.y.z]
//
// This will replace the contents of the src/PCRE directory and update the generated files.
// Running this script without --zip will update the generated files from the existing directory.

#:include ../PCRE.NET.Analyzers/Analyzers/CodeWriter.cs

using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using System.Xml.XPath;
using PCRE.Analyzers;

var rootPath = GetRepositoryRootPath();
var pcre2SrcDir = Path.Combine(rootPath, "src", "PCRE", "src");

Console.WriteLine();
Console.WriteLine($"Updating PCRE2 in repository: {rootPath}");

string? argZip = null, argVersion = null;
string pcreNetVersion, pcre2Version;
var writer = new CodeWriter();

try
{
    ParseArgs();
    ExtractZip();
    ReadPcre2Version();
    ReadOrPatchPcreNetVersion();
    PatchPcre2();
    UpdatePcreConstants();
    UpdatePcreErrorCode();
    UpdateReadme();

    Console.WriteLine();
    Console.WriteLine($"PCRE.NET v{pcreNetVersion} was successfully updated to PCRE2 v{pcre2Version}");
}
catch (ArgumentException ex)
{
    ReportError(ex.Message);
    return 1;
}
catch (Exception ex)
{
    ReportError($"Error: {ex}");
    return 1;
}

return 0;

static string GetRepositoryRootPath()
{
    for (var path = Environment.CurrentDirectory; path is not null; path = Path.GetDirectoryName(path))
    {
        if (Directory.Exists(Path.Combine(path, ".git")))
            return path;
    }

    throw new InvalidOperationException("Could not find the repository root path.");
}

void ParseArgs()
{
    for (var i = 0; i < args.Length; ++i)
    {
        switch (args[i])
        {
            case "--zip" when argZip is null:
                argZip = ReadNextArg() ?? throw new ArgumentException("--zip requires a path to the PCRE2 zip file.");
                break;

            case "--version" when argVersion is null:
                argVersion = ReadNextArg() ?? throw new ArgumentException("--version requires a PCRE.NET version.");
                break;

            case "--help" or "-h":
                Console.WriteLine("Usage: dotnet UpdatePcre2.cs -- [--zip path/to/pcre2.zip] [--version x.y.z]");
                Environment.Exit(0);
                break;

            default:
                throw new ArgumentException($"Unexpected argument: {args[i]}");
        }

        continue;

        string? ReadNextArg()
            => i + 1 < args.Length && !string.IsNullOrWhiteSpace(args[i + 1]) && !args[i + 1].StartsWith("--") ? args[++i] : null;
    }
}

void ExtractZip()
{
    if (argZip is null)
        return;

    var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());

    try
    {
        ZipFile.ExtractToDirectory(argZip, tempDir, overwriteFiles: true);
        var targetDir = Path.Combine(rootPath, "src", "PCRE");
        Directory.Delete(targetDir, recursive: true);
        Directory.Move(Path.Combine(tempDir, Path.GetFileNameWithoutExtension(argZip)), targetDir);
    }
    finally
    {
        Directory.Delete(tempDir, recursive: true);
    }

    ReportSuccess($"Extracted PCRE2: {argZip}");
}

void ReadPcre2Version()
{
    pcre2Version = Regex.Match(
        File.ReadAllText(Path.Combine(pcre2SrcDir, "config.h.generic")),
        """
        ^\s*#define\s+PACKAGE_VERSION\s+"(?<version>[\w.-]+)"
        """,
        RegexOptions.CultureInvariant | RegexOptions.Multiline
    ).Groups["version"].Value;

    if (string.IsNullOrEmpty(pcre2Version))
        throw new InvalidOperationException("Could not retrieve the PCRE2 version.");

    ReportSuccess($"PCRE2 version: {pcre2Version}");
}

void ReadOrPatchPcreNetVersion()
{
    var versionFilePath = Path.Combine(rootPath, "src", "Version.props");

    var document = XDocument.Load(versionFilePath, LoadOptions.PreserveWhitespace);
    var versionElement = document.XPathSelectElement("/Project/PropertyGroup/Version") ?? throw new InvalidOperationException("Could not retrieve the PCRE.NET version.");

    if (argVersion is null)
    {
        pcreNetVersion = versionElement.Value.Trim();

        if (string.IsNullOrEmpty(pcreNetVersion))
            throw new InvalidOperationException("Could not retrieve the PCRE.NET version.");
    }
    else
    {
        if (!Regex.IsMatch(argVersion, @"^\d+\.\d+\.\d+(?:-\w+)?$", RegexOptions.CultureInvariant))
            throw new ArgumentException($"Invalid version: {argVersion}");

        pcreNetVersion = versionElement.Value = argVersion;

        File.WriteAllLines(
            versionFilePath,
            [document.ToString(SaveOptions.DisableFormatting).Trim()]
        );
    }

    ReportSuccess($"PCRE.NET version: {pcreNetVersion}");
}

void PatchPcre2()
{
    (string fileName, string[] includes)[] patches =
    [
        ("pcre2.h", ["pcre2.h.generic"]),
        ("pcre2_chartables.c", ["pcre2_chartables.c.dist"]),
        ("config.h", ["../../PCRE.NET.Native/pcre2config.h", "config.h.generic"])
    ];

    foreach (var (fileName, filesToInclude) in patches)
    {
        var identifier = $"PCRENET_{fileName.Replace('.', '_').ToUpperInvariant()}";
        var isHeaderFile = fileName.EndsWith(".h", StringComparison.Ordinal);

        writer.Clear()
              .AppendLine()
              .AppendLine("/* Generated by UpdatePcre2.cs */")
              .AppendLine();

        if (isHeaderFile)
        {
            writer.AppendLine($"#ifndef {identifier}")
                  .AppendLine($"#define {identifier}")
                  .AppendLine();
        }

        foreach (var fileToInclude in filesToInclude)
        {
            writer.AppendLine($"""
                #include "{fileToInclude}"
                """
            );
        }

        if (isHeaderFile)
        {
            writer.AppendLine()
                  .AppendLine($"#endif /* {identifier} */");
        }

        File.WriteAllText(
            Path.Combine(pcre2SrcDir, fileName),
            writer.ToString().ReplaceLineEndings("\n")
        );
    }

    ReportSuccess("PCRE2 patched");
}

void UpdatePcreConstants()
{
    Pcre2Constants.ReadFrom(Path.Combine(pcre2SrcDir, "pcre2.h.generic"));

    writer.Clear().AppendLine(
        """
        //------------------------------------------------------------------------------
        // <auto-generated>
        //     This code was generated by UpdatePcre2.cs - do not update manually.
        // </auto-generated>
        //------------------------------------------------------------------------------

        #nullable enable

        namespace PCRE.Internal;

        """
    );

    using (writer.WriteBlock("internal static class PcreConstants"))
    {
        foreach (var constant in Pcre2Constants.Items)
        {
            var type = constant.IsError ? "int" : "uint";
            writer.AppendLine($"public const {type} {constant.Name} = {constant.Value};");
        }
    }

    File.WriteAllText(
        Path.Combine(rootPath, "src", "PCRE.NET", "Internal", "PcreConstants.cs"),
        writer.ToString()
    );

    ReportSuccess("PcreConstants.cs updated");
}

void UpdatePcreErrorCode()
{
    var errorCodeFilePath = Path.Combine(rootPath, "src", "PCRE.NET", "PcreErrorCode.cs");
    var fileContents = File.ReadAllText(errorCodeFilePath);

    var match = Regex.Match(
        fileContents,
        """
        ^[ ]*\#region[ ]+Generated\b.*?\n
        (?<generated>.*?)
        ^[ ]*\#endregion\b.*?\n
        """,
        RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace | RegexOptions.Singleline | RegexOptions.Multiline
    );

    if (!match.Success)
        throw new InvalidOperationException("Could not find the generated region in PcreErrorCode.cs.");

    var generatedGroup = match.Groups["generated"];
    writer.Clear().AppendLine(fileContents[..generatedGroup.Index]);

    using (writer.Indented())
    {
        var errorMessages = Pcre2ErrorMessage.ParseErrorFile(Path.Combine(pcre2SrcDir, "pcre2_error.c"))
                                             .ToDictionary(i => i.Value);

        foreach (var constant in Pcre2Constants.Items.Where(i => i.IsError))
        {
            var errorMessage = constant.Name switch
            {
                "PCRE2_ERROR_CALLOUT_MAX" => "The maximum error code that a match callout may return for application-defined errors.",
                _                         => errorMessages[int.Parse(constant.Value)].ToXmlDocComment()
            };

            var remarks = constant.Name switch
            {
                "PCRE2_ERROR_CALLOUT_MAX" => """Match callout return values from here downwards are passed unchanged to the caller of the matching function (as are also <see cref="Callout"/> and <see cref="NoMatch"/>).""",
                _                         => null
            };

            writer.AppendLine("/// <summary>");
            writer.AppendLine($"/// <c>{constant.Name}</c> - {errorMessage}");
            writer.AppendLine("/// </summary>");

            if (!string.IsNullOrEmpty(remarks))
            {
                writer.AppendLine("/// <remarks>");
                writer.AppendLine($"/// {remarks}");
                writer.AppendLine("/// </remarks>");
            }

            writer.AppendLine($"{constant.MemberName} = PcreConstants.{constant.Name},");
            writer.AppendLine();
        }
    }

    writer.AppendLine().Append(fileContents[(generatedGroup.Index + generatedGroup.Length)..]);
    File.WriteAllText(errorCodeFilePath, writer.ToString());

    ReportSuccess("PcreErrorCode.cs updated");
}

void UpdateReadme()
{
    var readmePath = Path.Combine(rootPath, "README.md");
    var nuGetReadmePath = Path.Combine(rootPath, "src", "NuGetReadme.md");

    File.WriteAllText(
        readmePath,
        File.ReadAllText(readmePath)
            .ForceReplaceRegex(
                """https://img\.shields\.io/badge/pcre2-v(?<pcreVersion>[\d.]+(?:--RC\d+)?)-blue\.svg""",
                _ => $"https://img.shields.io/badge/pcre2-v{pcre2Version.Replace("-", "--")}-blue.svg",
                RegexOptions.CultureInvariant
            )
    );

    File.WriteAllText(
        nuGetReadmePath,
        File.ReadAllText(nuGetReadmePath)
            .ForceReplaceRegex(
                """
                (?<pre> ^ \*\*v )
                (?<libVersion>   [\d.]+ (?:-\w+)? )
                (?<mid> \*\*[ ]is[ ]based[ ]on[ ]PCRE2[ ]\*\*v )
                (?<pcre2Version> [\d.]+ (?:-\w+)? )
                (?<post> \*\*\. )
                """,
                m => $"{m.Groups["pre"].Value}{pcreNetVersion}{m.Groups["mid"].Value}{pcre2Version}{m.Groups["post"].Value}",
                RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace | RegexOptions.Multiline
            )
    );

    ReportSuccess("Readme updated");
}

void ReportSuccess(string message)
    => Console.WriteLine($" ✅ {message}");

void ReportError(string message)
    => Console.WriteLine($" ❌ {message}");

internal readonly record struct Pcre2Constant(string Name, string Value)
{
    public bool IsError => Name.StartsWith("PCRE2_ERROR_", StringComparison.Ordinal);
    public string MemberName => Pcre2Constants.ToMemberName(Name);
}

internal readonly record struct Pcre2ErrorMessage(int Value, string Message)
{
    public static IEnumerable<Pcre2ErrorMessage> ParseErrorFile(string filePath)
    {
        // That's not the cleanest method, but the native library is not compiled at this point...

        using var enumerator = File.ReadLines(filePath).GetEnumerator();

        enumerator.AdvanceToLineContaining("#define COMPILE_ERROR_TEXTS");

        while (true)
        {
            var line = enumerator.AdvanceToNextLine().Trim();

            if (ShouldStopAtLine(line))
                break;

            yield return ParseMessageLine(line);
        }

        enumerator.AdvanceToLineContaining("#define MATCH_ERROR_TEXTS");

        while (true)
        {
            var line = enumerator.AdvanceToNextLine().Trim();

            if (ShouldStopAtLine(line))
                break;

            var errorMessage = ParseMessageLine(line);

            if (errorMessage.Value == 0)
                continue;

            yield return errorMessage with { Value = -errorMessage.Value };
        }
    }

    private static bool ShouldStopAtLine(string line)
        => !line.StartsWith("X(e");

    private static Pcre2ErrorMessage ParseMessageLine(string line)
    {
        var match = Regex.Match(
            line,
            """
            ^X \s* \( \s*
            e(?<value>[0-9]+)
            \s* , \s*
            (?<message>.*?)
            \s* \) \s*
            (?: /\* .*? \*/ \s* )?
            \\?$
            """,
            RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace
        );

        if (!match.Success)
            throw new InvalidOperationException($"Unexpected line format: {line}");

        var value = int.Parse(match.Groups["value"].Value);
        var message = match.Groups["message"].Value;

        message = message switch
        {
            "PCRE2_ERROR_BACKSLASH_C_SYNTAX_MESSAGE"                => "\\c must be followed by a printable ASCII character",
            _ when message.StartsWith('"') && message.EndsWith('"') => message[1..^1],
            _                                                       => throw new InvalidOperationException($"Unexpected message: {message}")
        };

        message = message.Replace("\\\"", "\"")
                         .Replace("""\\""", """\""")
                         .Replace("""in UTF-" XSTRING(PCRE2_CODE_UNIT_WIDTH) " mode""", "in the used UTF mode")
                         .Replace(""" (maximum " XSTRING(MAX_NAME_SIZE) " code units)""", string.Empty)
                         .Replace(""" (maximum " XSTRING(MAX_NAME_COUNT) ")""", string.Empty);

        if (message.Contains("XSTRING"))
            throw new InvalidOperationException($"Unexpected XSTRING in message: {message}");

        return new Pcre2ErrorMessage(value, message);
    }

    public string ToXmlDocComment()
    {
        var errorMessage = WebUtility.HtmlEncode(Message)
                                     .Replace("&#39;", "'");

        errorMessage = Regex.Replace(
            errorMessage,
            """
            (?<=^|[ (])
            (?:
                [a-z0-9]+_[a-z0-9_]+ \(\)  # Function
                | \\   [^ ]+               # Escape
                | \(\? [^ ]+               # Group
                | \(\* [a-zA-Z_]+ \)       # Verb
                | { [^}]+ }                # Braces
                | (?! POSIX | ASCII | UTF | UCP | DFA | JIT | RFC ) [A-Z]{2,}
                | (?! - ) \W+
                | ^erroroffset
                | \$_
            )
            (?=[ :),]|$)
            """,
            "<c>$0</c>",
            RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace
        );

        errorMessage = errorMessage.Replace("</c><c>", string.Empty)
                                   .Replace(",</c>", "</c>,");

        if (char.IsLower(errorMessage[0]))
            errorMessage = char.ToUpperInvariant(errorMessage[0]) + errorMessage[1..];

        var lastChar = errorMessage[^1];
        if ((!char.IsPunctuation(lastChar) || lastChar is ')') && (!errorMessage.EndsWith("</c>") || errorMessage.EndsWith("()</c>")))
            errorMessage += ".";

        errorMessage = Regex.Replace(
            errorMessage,
            @"\bPCRE2_[A-Z0-9_]+",
            m => Pcre2Constants.ToXmlDocSeeCref(m.Value)
        );

        errorMessage = errorMessage.Replace("INT_MAX", "<see cref=\"int.MaxValue\"/>")
                                   .Replace("SIZE_MAX", "<see cref=\"nuint\"/>.<c>MaxValue</c>");

        return errorMessage;
    }
}

file static class Extensions
{
    extension(IEnumerator<string> enumerator)
    {
        public string AdvanceToNextLine()
            => enumerator.MoveNext() ? enumerator.Current : throw new InvalidOperationException("Could not advance to the next line.");

        public void AdvanceToLineContaining(string content)
        {
            while (enumerator.MoveNext())
            {
                if (enumerator.Current.Contains(content))
                    return;
            }

            throw new InvalidOperationException($"Could not find '{content}'.");
        }
    }

    extension(string value)
    {
        public string ForceReplaceRegex([StringSyntax(StringSyntaxAttribute.Regex)] string regex, Func<Match, string> replacement, RegexOptions options)
        {
            var hasMatch = false;

            var result = Regex.Replace(value, regex, match =>
            {
                hasMatch = true;
                return replacement(match);
            }, options);

            return hasMatch ? result : throw new InvalidOperationException($"No matches found for regex: {regex}");
        }
    }
}

file static class Pcre2Constants
{
    public static IReadOnlyList<Pcre2Constant> Items { get; private set; } = [];

    public static void ReadFrom(string headerPath)
        => Items = [.. Parse(headerPath)];

    private static IEnumerable<Pcre2Constant> Parse(string headerPath)
    {
        var commentRe = new Regex(
            @"/\* .*? \*/",
            RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace
        );

        var defineRe = new Regex(
            """
            ^ \s* \# \s* define \s+
            (?<name>PCRE2_\w+) \s+
            \(? \s*
                (?<value> -? (?:0x)? [0-9]+ )
                [uU]?
            \s* \)?
            \s* $
            """,
            RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace | RegexOptions.Multiline
        );

        foreach (var rawLine in File.ReadLines(headerPath))
        {
            if (rawLine.Contains("Obsolete", StringComparison.OrdinalIgnoreCase))
                continue;

            var line = commentRe.Replace(rawLine, string.Empty);
            var match = defineRe.Match(line);

            if (!match.Success)
                continue;

            var (name, value) = (match.Groups["name"].Value, match.Groups["value"].Value);

            if (name is "PCRE2_MAJOR" or "PCRE2_MINOR" or "PCRE2_LOCAL_WIDTH")
                continue;

            yield return new Pcre2Constant(name, value);
        }
    }

    public static string ToMemberName(string constantName)
    {
        if (!constantName.StartsWith("PCRE2_", StringComparison.Ordinal))
            throw new InvalidOperationException($"Invalid constant name: '{constantName}'");

        var memberName = constantName;

        foreach (var cut in _cutPositions)
        {
            if (constantName == cut.Replace("|", string.Empty))
            {
                memberName = cut.Replace("|", "_");
                break;
            }
        }

        memberName = Regex.Replace(
            memberName,
            """
            ^PCRE2_
            (?:
                (?: EXTRA | ERROR | INFO | CONFIG ) _
            )?
            """,
            string.Empty,
            RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace
        );

        memberName = Regex.Replace(
            memberName.ToLowerInvariant(),
            @"(?:^|_)(?<char>\w)",
            m => m.Groups["char"].Value.ToUpperInvariant()
        );

        return memberName;
    }

    private static string? ToMemberClass(string constantName)
    {
        if (Items.All(i => i.Name != constantName))
            return null;

        if (constantName.StartsWith("PCRE2_EXTRA_", StringComparison.Ordinal))
            return "PcreExtraCompileOptions";

        if (constantName.StartsWith("PCRE2_ERROR_", StringComparison.Ordinal))
            return "PcreErrorCode";

        if (constantName.StartsWith("PCRE2_INFO_", StringComparison.Ordinal))
            return "PcrePatternInfo";

        if (constantName.StartsWith("PCRE2_CONFIG_", StringComparison.Ordinal))
            return "PcreBuildInfo";

        return "PcreOptions";
    }

    public static string ToXmlDocSeeCref(string constantName)
    {
        if (ToMemberClass(constantName) is { } memberClass)
            return $"""<see cref="{memberClass}.{ToMemberName(constantName)}"/>""";

        return $"<c>{constantName}</c>";
    }

    private static readonly string[] _cutPositions =
    [
        "PCRE2_END|ANCHORED",
        "PCRE2_ALT_BS|U|X",
        "PCRE2_DOLLAR_END|ONLY",
        "PCRE2_DOT|ALL",
        "PCRE2_DUP|NAMES",
        "PCRE2_FIRST|LINE",
        "PCRE2_MULTI|LINE",
        "PCRE2_NO_DOT|STAR_ANCHOR",
        "PCRE2_ALT_VERB|NAMES",

        "PCRE2_EXTRA_ALT_BS|U|X",
        "PCRE2_EXTRA_ALLOW_LOOKAROUND_BS|K",
        "PCRE2_EXTRA_ASCII_BS|D",
        "PCRE2_EXTRA_ASCII_BS|S",
        "PCRE2_EXTRA_ASCII_BS|W",

        "PCRE2_NOT|BOL",
        "PCRE2_NOT|EOL",
        "PCRE2_NOT|EMPTY",
        "PCRE2_NOT|EMPTY_AT|START",
        "PCRE2_DISABLE_RECURSE|LOOP_CHECK",
        "PCRE2_CONVERT_GLOB_NO_STAR|STAR",
        "PCRE2_NEWLINE_CR|LF",
        "PCRE2_NEWLINE_ANY|CR|LF",
        "PCRE2_BSR_ANY|CRLF",

        "PCRE2_ERROR_QUERY_BAR|JX_NEST_TOO_DEEP",
        "PCRE2_ERROR_E|CLASS_NEST_TOO_DEEP",
        "PCRE2_ERROR_E|CLASS_INVALID_OPERATOR",
        "PCRE2_ERROR_E|CLASS_UNEXPECTED_OPERATOR",
        "PCRE2_ERROR_E|CLASS_EXPECTED_OPERAND",
        "PCRE2_ERROR_E|CLASS_MIXED_OPERATORS",
        "PCRE2_ERROR_E|CLASS_HINT_SQUARE_BRACKET",
        "PCRE2_ERROR_PERL_E|CLASS_UNEXPECTED_EXPR",
        "PCRE2_ERROR_PERL_E|CLASS_EMPTY_EXPR",
        "PCRE2_ERROR_PERL_E|CLASS_MISSING_CLOSE",
        "PCRE2_ERROR_PERL_E|CLASS_UNEXPECTED_CHAR",
        "PCRE2_ERROR_NULL_ERROR|OFFSET",
        "PCRE2_ERROR_NO|MATCH",
        "PCRE2_ERROR_BAD|DATA",
        "PCRE2_ERROR_MIXED|TABLES",
        "PCRE2_ERROR_BAD|MAGIC",
        "PCRE2_ERROR_BAD|MODE",
        "PCRE2_ERROR_BAD|OFFSET",
        "PCRE2_ERROR_BAD|OPTION",
        "PCRE2_ERROR_BAD|REPLACEMENT",
        "PCRE2_ERROR_BAD|UTF|OFFSET",
        "PCRE2_ERROR_DFA_BAD|RESTART",
        "PCRE2_ERROR_DFA_U|COND",
        "PCRE2_ERROR_DFA_U|FUNC",
        "PCRE2_ERROR_DFA_U|ITEM",
        "PCRE2_ERROR_DFA_WS|SIZE",
        "PCRE2_ERROR_JIT_BAD|OPTION",
        "PCRE2_ERROR_JIT_STACK|LIMIT",
        "PCRE2_ERROR_MATCH|LIMIT",
        "PCRE2_ERROR_NO|MEMORY",
        "PCRE2_ERROR_NO|SUBSTRING",
        "PCRE2_ERROR_NO|UNIQUE|SUBSTRING",
        "PCRE2_ERROR_RECURSE|LOOP",
        "PCRE2_ERROR_DEPTH|LIMIT",
        "PCRE2_ERROR_BAD|OFFSET|LIMIT",
        "PCRE2_ERROR_BAD|REP|ESCAPE",
        "PCRE2_ERROR_REP|MISSING|BRACE",
        "PCRE2_ERROR_BAD|SUBSTITUTION",
        "PCRE2_ERROR_BAD|SUBS|PATTERN",
        "PCRE2_ERROR_TOO|MANY|REPLACE",
        "PCRE2_ERROR_BAD|SERIALIZED|DATA",
        "PCRE2_ERROR_HEAP|LIMIT",
        "PCRE2_ERROR_CONVERT|SYNTAX",
        "PCRE2_ERROR_INTERNAL_DUP|MATCH",
        "PCRE2_ERROR_DFA_U|INVALID_UTF",
        "PCRE2_ERROR_INVALID|OFFSET",
        "PCRE2_ERROR_JIT|UNSUPPORTED",
        "PCRE2_ERROR_REPLACE|CASE",
        "PCRE2_ERROR_TOO|LARGE|REPLACE",
        "PCRE2_ERROR_DIFF|SUBS|PATTERN",
        "PCRE2_ERROR_DIFF|SUBS|SUBJECT",
        "PCRE2_ERROR_DIFF|SUBS|OFFSET",
        "PCRE2_ERROR_DIFF|SUBS|OPTIONS",
        "PCRE2_ERROR_BAD|BACKSLASH|K",
        "PCRE2_ERROR_PARTIAL|SUBS",
        "PCRE2_ERROR_BAD|OFFSET|LIMIT|VALUE",
        "PCRE2_ERROR_FRESH|MATCH|DATA",

        "PCRE2_INFO_ALL|OPTIONS",
        "PCRE2_INFO_ARG|OPTIONS",
        "PCRE2_INFO_BACK|REF|MAX",
        "PCRE2_INFO_BS|R",
        "PCRE2_INFO_CAPTURE|COUNT",
        "PCRE2_INFO_FIRST|CODE|UNIT",
        "PCRE2_INFO_FIRST|CODE|TYPE",
        "PCRE2_INFO_FIRST|BITMAP",
        "PCRE2_INFO_HAS|CR|OR|LF",
        "PCRE2_INFO_J|CHANGED",
        "PCRE2_INFO_JIT|SIZE",
        "PCRE2_INFO_LAST|CODE|UNIT",
        "PCRE2_INFO_LAST|CODE|TYPE",
        "PCRE2_INFO_MATCH|EMPTY",
        "PCRE2_INFO_MATCH|LIMIT",
        "PCRE2_INFO_MAX|LOOKBEHIND",
        "PCRE2_INFO_MIN|LENGTH",
        "PCRE2_INFO_NAME|COUNT",
        "PCRE2_INFO_NAME|ENTRY|SIZE",
        "PCRE2_INFO_NAME|TABLE",
        "PCRE2_INFO_NEW|LINE",
        "PCRE2_INFO_DEPTH|LIMIT",
        "PCRE2_INFO_HAS|BACKSLASH|C",
        "PCRE2_INFO_FRAME|SIZE",
        "PCRE2_INFO_HEAP|LIMIT",
        "PCRE2_INFO_EXTRA|OPTIONS",

        "PCRE2_CONFIG_BS|R",
        "PCRE2_CONFIG_JIT|TARGET",
        "PCRE2_CONFIG_LINK|SIZE",
        "PCRE2_CONFIG_MATCH|LIMIT",
        "PCRE2_CONFIG_NEW|LINE",
        "PCRE2_CONFIG_PARENS|LIMIT",
        "PCRE2_CONFIG_DEPTH|LIMIT",
        "PCRE2_CONFIG_HEAP|LIMIT",

        "PCRE2_DOT|STAR_ANCHOR",
        "PCRE2_DOT|STAR_ANCHOR_OFF",
        "PCRE2_CALLOUT_START|MATCH",
    ];
}
