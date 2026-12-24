using System.Text.RegularExpressions;

namespace Broadcast.Protocols.Snmp;

/// <summary>
/// Pure SMIv1 / SMIv2 MIB text parser (zero file I/O or sockets).
/// Resolves MODULE-IDENTITY, OBJECT-IDENTITY, OBJECT IDENTIFIER, OBJECT-TYPE,
/// TEXTUAL-CONVENTION, NOTIFICATION-TYPE, TRAP-TYPE and IMPORTS dependencies.
/// </summary>
public static class MibParser
{
    private static readonly IReadOnlyDictionary<string, string> StandardSmiRoots =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["iso"] = "1",
            ["org"] = "1.3",
            ["dod"] = "1.3.6",
            ["internet"] = "1.3.6.1",
            ["directory"] = "1.3.6.1.1",
            ["mgmt"] = "1.3.6.1.2",
            ["mib-2"] = "1.3.6.1.2.1",
            ["mib_2"] = "1.3.6.1.2.1",
            ["system"] = "1.3.6.1.2.1.1",
            ["interfaces"] = "1.3.6.1.2.1.2",
            ["transmission"] = "1.3.6.1.2.1.10",
            ["experimental"] = "1.3.6.1.3",
            ["private"] = "1.3.6.1.4",
            ["enterprises"] = "1.3.6.1.4.1",
            ["security"] = "1.3.6.1.5",
            ["snmpV2"] = "1.3.6.1.6",
            ["snmpDomains"] = "1.3.6.1.6.1",
            ["snmpProxys"] = "1.3.6.1.6.2",
            ["snmpModules"] = "1.3.6.1.6.3",
            ["zeroDotZero"] = "0.0"
        };

    private static readonly HashSet<string> BuiltinSmiModules = new(StringComparer.OrdinalIgnoreCase)
    {
        "SNMPv2-SMI",
        "SNMPv2-TC",
        "SNMPv2-CONF",
        "RFC1155-SMI",
        "RFC-1212",
        "RFC-1215",
        "RFC1213-MIB"
    };

    private static readonly Regex ModuleNameRegex = new(
        @"([A-Za-z][A-Za-z0-9_-]*)\s+DEFINITIONS\s*::=\s*BEGIN",
        RegexOptions.Compiled);

    private static readonly Regex ImportsBlockRegex = new(
        @"IMPORTS\b([\s\S]*?);",
        RegexOptions.Compiled);

    private static readonly Regex FromModuleRegex = new(
        @"\bFROM\s+([A-Za-z][A-Za-z0-9_-]*)",
        RegexOptions.Compiled);

    private static readonly Regex ObjectIdentifierRegex = new(
        @"([a-z][A-Za-z0-9_-]*)\s+OBJECT\s+IDENTIFIER\s*::=\s*\{\s*([^}]+)\}",
        RegexOptions.Compiled);

    private static readonly Regex ModuleIdentityRegex = new(
        @"([a-z][A-Za-z0-9_-]*)\s+(?:MODULE-IDENTITY|OBJECT-IDENTITY)\b([\s\S]*?)::=\s*\{\s*([^}]+)\}",
        RegexOptions.Compiled);

    private static readonly Regex ObjectTypeRegex = new(
        @"([a-z][A-Za-z0-9_-]*)\s+OBJECT-TYPE\b([\s\S]*?)::=\s*\{\s*([^}]+)\}",
        RegexOptions.Compiled);

    private static readonly Regex TextualConventionRegex = new(
        @"([A-Z][A-Za-z0-9_-]*)\s*::=\s*TEXTUAL-CONVENTION\b([\s\S]*?)SYNTAX\s+([^\r\n{]+(?:\{[^}]*\})?)",
        RegexOptions.Compiled);

    private static readonly Regex NotificationTypeRegex = new(
        @"([a-z][A-Za-z0-9_-]*)\s+NOTIFICATION-TYPE\b([\s\S]*?)::=\s*\{\s*([^}]+)\}",
        RegexOptions.Compiled);

    private static readonly Regex TrapTypeRegex = new(
        @"([a-z][A-Za-z0-9_-]*)\s+TRAP-TYPE\b([\s\S]*?)::=\s*(\d+)",
        RegexOptions.Compiled);

    private static readonly Regex SyntaxBlockRegex = new(
        @"SYNTAX\s+([^\r\n{]+(?:\{[^}]*\})?)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex EnumPairRegex = new(
        @"([A-Za-z0-9_-]+)\s*\(\s*(-?\d+)\s*\)",
        RegexOptions.Compiled);

    private static readonly Regex UnitsRegex = new(
        @"UNITS\s+""([^""]*)""",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex DescriptionRegex = new(
        @"DESCRIPTION\s+""([\s\S]*?)""",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex EnterpriseRegex = new(
        @"ENTERPRISE\s+([A-Za-z][A-Za-z0-9_-]*)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private sealed record RawSymbol(
        string Name,
        string ModuleName,
        MibObjectKind Kind,
        string ParentSpec,
        string? Body);

    private sealed record TextualConventionDef(
        string Syntax,
        SnmpDataType DataType,
        IReadOnlyDictionary<string, string>? EnumMap);

    public static string ExtractModuleName(string mibContent)
    {
        if (string.IsNullOrWhiteSpace(mibContent))
        {
            return "UNKNOWN-MIB";
        }

        var cleaned = StripComments(mibContent);
        var match = ModuleNameRegex.Match(cleaned);
        return match.Success ? match.Groups[1].Value : "UNKNOWN-MIB";
    }

    public static IReadOnlyList<string> ExtractImportedModules(string mibContent)
    {
        if (string.IsNullOrWhiteSpace(mibContent))
        {
            return [];
        }

        var cleaned = StripComments(mibContent);
        var imports = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match imp in ImportsBlockRegex.Matches(cleaned))
        {
            foreach (Match fromMatch in FromModuleRegex.Matches(imp.Groups[1].Value))
            {
                var mod = fromMatch.Groups[1].Value;
                if (!BuiltinSmiModules.Contains(mod))
                {
                    imports.Add(mod);
                }
            }
        }

        return imports.ToArray();
    }

    public static MibParseResult Parse(string mibContent)
    {
        ArgumentNullException.ThrowIfNull(mibContent);
        return ParseMany([mibContent]);
    }

    public static MibParseResult ParseMany(IEnumerable<string> mibContents)
    {
        ArgumentNullException.ThrowIfNull(mibContents);

        var modules = new List<string>();
        var importedModules = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rawSymbols = new List<RawSymbol>();
        var warnings = new List<string>();
        var textualConventions = SeedBuiltinTextualConventions();

        foreach (var rawText in mibContents)
        {
            if (string.IsNullOrWhiteSpace(rawText)) continue;
            var cleaned = StripComments(rawText);

            var modMatch = ModuleNameRegex.Match(cleaned);
            var moduleName = modMatch.Success ? modMatch.Groups[1].Value : "UNKNOWN-MIB";
            if (!modules.Contains(moduleName, StringComparer.OrdinalIgnoreCase))
            {
                modules.Add(moduleName);
            }

            foreach (Match imp in ImportsBlockRegex.Matches(cleaned))
            {
                foreach (Match fromMatch in FromModuleRegex.Matches(imp.Groups[1].Value))
                {
                    importedModules.Add(fromMatch.Groups[1].Value);
                }
            }

            foreach (Match tc in TextualConventionRegex.Matches(cleaned))
            {
                var tcName = tc.Groups[1].Value;
                var tcSyntaxRaw = tc.Groups[3].Value;
                var (syntaxText, dt, enumMap) = ParseSyntaxCore(tcSyntaxRaw, textualConventions);
                textualConventions[tcName] = new TextualConventionDef(syntaxText ?? tcName, dt, enumMap);
            }

            foreach (Match m in ObjectIdentifierRegex.Matches(cleaned))
            {
                rawSymbols.Add(new RawSymbol(
                    m.Groups[1].Value,
                    moduleName,
                    MibObjectKind.Node,
                    m.Groups[2].Value,
                    null));
            }

            foreach (Match m in ModuleIdentityRegex.Matches(cleaned))
            {
                rawSymbols.Add(new RawSymbol(
                    m.Groups[1].Value,
                    moduleName,
                    MibObjectKind.Node,
                    m.Groups[3].Value,
                    m.Groups[2].Value));
            }

            foreach (Match m in ObjectTypeRegex.Matches(cleaned))
            {
                var name = m.Groups[1].Value;
                var body = m.Groups[2].Value;
                var parentSpec = m.Groups[3].Value;
                var kind = ClassifyObjectType(name, body);
                rawSymbols.Add(new RawSymbol(name, moduleName, kind, parentSpec, body));
            }

            foreach (Match m in NotificationTypeRegex.Matches(cleaned))
            {
                rawSymbols.Add(new RawSymbol(
                    m.Groups[1].Value,
                    moduleName,
                    MibObjectKind.Notification,
                    m.Groups[3].Value,
                    m.Groups[2].Value));
            }

            foreach (Match m in TrapTypeRegex.Matches(cleaned))
            {
                var trapBody = m.Groups[2].Value;
                var trapNum = m.Groups[3].Value;
                var entMatch = EnterpriseRegex.Match(trapBody);
                var ent = entMatch.Success ? entMatch.Groups[1].Value : "enterprises";
                rawSymbols.Add(new RawSymbol(
                    m.Groups[1].Value,
                    moduleName,
                    MibObjectKind.Notification,
                    $"{ent} 0 {trapNum}",
                    trapBody));
            }
        }

        var loadedSet = new HashSet<string>(modules, StringComparer.OrdinalIgnoreCase);
        var missingModules = importedModules
            .Where(m => !loadedSet.Contains(m) && !BuiltinSmiModules.Contains(m))
            .OrderBy(m => m, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        // Iteratively resolve symbolic parent OIDs.
        var oidMap = new Dictionary<string, string>(StandardSmiRoots, StringComparer.Ordinal);
        var kindMap = new Dictionary<string, MibObjectKind>(StringComparer.Ordinal);
        foreach (var sym in rawSymbols)
        {
            kindMap[sym.Name] = sym.Kind;
        }

        var unresolved = new List<RawSymbol>(rawSymbols);
        var progress = true;
        while (unresolved.Count > 0 && progress)
        {
            progress = false;
            for (var i = unresolved.Count - 1; i >= 0; i--)
            {
                var sym = unresolved[i];
                if (TryResolveParentSpec(sym.ParentSpec, oidMap, out var resolvedOid))
                {
                    oidMap[sym.Name] = resolvedOid;
                    unresolved.RemoveAt(i);
                    progress = true;
                }
            }
        }

        foreach (var rem in unresolved)
        {
            warnings.Add($"Unresolved parent for '{rem.Name}' ({rem.ParentSpec.Trim()}).");
        }

        var nodes = new List<MibParsedNode>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var sym in rawSymbols)
        {
            if (!oidMap.TryGetValue(sym.Name, out var baseOid)) continue;
            if (!seen.Add($"{sym.Name}|{baseOid}")) continue;

            var effectiveKind = sym.Kind;
            var parentToken = ExtractFirstParentToken(sym.ParentSpec);
            if (effectiveKind == MibObjectKind.Scalar &&
                parentToken is not null &&
                kindMap.TryGetValue(parentToken, out var pKind) &&
                pKind == MibObjectKind.Row)
            {
                effectiveKind = MibObjectKind.Column;
            }

            var queryMode = effectiveKind == MibObjectKind.Column
                ? SnmpQueryMode.Walk
                : SnmpQueryMode.Get;

            var queryOid = effectiveKind == MibObjectKind.Scalar
                ? $"{baseOid}.0"
                : baseOid;

            var (syntaxText, dataType, enumMap) = ParseSyntax(sym.Body, textualConventions);
            var unit = ParseUnits(sym.Body);
            var desc = ParseDescription(sym.Body);

            nodes.Add(new MibParsedNode(
                Name: sym.Name,
                Oid: queryOid,
                ModuleName: sym.ModuleName,
                Kind: effectiveKind,
                SuggestedDataType: dataType,
                SuggestedQueryMode: queryMode,
                Syntax: syntaxText,
                Unit: unit,
                Description: desc,
                EnumMap: enumMap));
        }

        return new MibParseResult(
            Modules: modules,
            Nodes: nodes.OrderBy(n => n.Oid, StringComparer.Ordinal).ToArray(),
            Warnings: warnings,
            MissingModules: missingModules);
    }

    private static Dictionary<string, TextualConventionDef> SeedBuiltinTextualConventions() =>
        new(StringComparer.Ordinal)
        {
            ["TruthValue"] = new TextualConventionDef(
                "TruthValue",
                SnmpDataType.Boolean,
                new Dictionary<string, string> { ["1"] = "true", ["2"] = "false" }),
            ["DisplayString"] = new TextualConventionDef("DisplayString", SnmpDataType.String, null),
            ["RowStatus"] = new TextualConventionDef(
                "RowStatus",
                SnmpDataType.Enum,
                new Dictionary<string, string>
                {
                    ["1"] = "active",
                    ["2"] = "notInService",
                    ["3"] = "notReady",
                    ["4"] = "createAndGo",
                    ["5"] = "createAndWait",
                    ["6"] = "destroy"
                })
        };

    private static string StripComments(string input)
    {
        var lines = input.Split(['\r', '\n']);
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var inQuotes = false;
            for (var c = 0; c < line.Length - 1; c++)
            {
                if (line[c] == '"') inQuotes = !inQuotes;
                if (!inQuotes && line[c] == '-' && line[c + 1] == '-')
                {
                    lines[i] = line[..c];
                    break;
                }
            }
        }

        return string.Join('\n', lines);
    }

    private static MibObjectKind ClassifyObjectType(string name, string body)
    {
        if (Regex.IsMatch(body, @"SYNTAX\s+SEQUENCE\s+OF\b", RegexOptions.IgnoreCase))
        {
            return MibObjectKind.Table;
        }
        if (Regex.IsMatch(body, @"\bINDEX\s*\{", RegexOptions.IgnoreCase) ||
            name.EndsWith("Entry", StringComparison.Ordinal))
        {
            return MibObjectKind.Row;
        }
        return MibObjectKind.Scalar;
    }

    private static string? ExtractFirstParentToken(string parentSpec)
    {
        var tokens = TokenizeParentSpec(parentSpec);
        return tokens.Count > 0 ? tokens[0] : null;
    }

    private static bool TryResolveParentSpec(
        string parentSpec,
        IReadOnlyDictionary<string, string> oidMap,
        out string fullOid)
    {
        var tokens = TokenizeParentSpec(parentSpec);
        if (tokens.Count == 0)
        {
            fullOid = string.Empty;
            return false;
        }

        var parts = new List<string>();
        var first = tokens[0];
        if (int.TryParse(first, out _))
        {
            parts.Add(first);
        }
        else if (oidMap.TryGetValue(first, out var baseOid))
        {
            parts.Add(baseOid);
        }
        else
        {
            fullOid = string.Empty;
            return false;
        }

        for (var i = 1; i < tokens.Count; i++)
        {
            var tok = tokens[i];
            if (int.TryParse(tok, out _))
            {
                parts.Add(tok);
                continue;
            }

            var parenMatch = Regex.Match(tok, @"\((\d+)\)$");
            if (parenMatch.Success)
            {
                parts.Add(parenMatch.Groups[1].Value);
                continue;
            }

            if (oidMap.TryGetValue(tok, out var resolved))
            {
                parts.Clear();
                parts.Add(resolved);
                continue;
            }

            fullOid = string.Empty;
            return false;
        }

        fullOid = string.Join('.', parts);
        return !string.IsNullOrEmpty(fullOid);
    }

    private static List<string> TokenizeParentSpec(string parentSpec)
    {
        var normalized = Regex.Replace(parentSpec, @"\s+", " ").Trim();
        var rawTokens = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var result = new List<string>(rawTokens.Length);
        foreach (var t in rawTokens)
        {
            var m = Regex.Match(t, @"^([A-Za-z][A-Za-z0-9_-]*)\((\d+)\)$");
            if (m.Success)
            {
                result.Add(result.Count == 0 ? m.Groups[1].Value : m.Groups[2].Value);
            }
            else
            {
                result.Add(t);
            }
        }
        return result;
    }

    private static (string? Syntax, SnmpDataType DataType, IReadOnlyDictionary<string, string>? EnumMap) ParseSyntax(
        string? body,
        IReadOnlyDictionary<string, TextualConventionDef> textualConventions)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return (null, SnmpDataType.String, null);
        }

        var match = SyntaxBlockRegex.Match(body);
        if (!match.Success)
        {
            return (null, SnmpDataType.String, null);
        }

        return ParseSyntaxCore(match.Groups[1].Value, textualConventions);
    }

    private static (string? Syntax, SnmpDataType DataType, IReadOnlyDictionary<string, string>? EnumMap) ParseSyntaxCore(
        string rawSyntaxInput,
        IReadOnlyDictionary<string, TextualConventionDef> textualConventions)
    {
        var rawSyntax = Regex.Replace(rawSyntaxInput, @"\s+", " ").Trim();
        var braceIdx = rawSyntax.IndexOf('{');
        Dictionary<string, string>? enumMap = null;
        if (braceIdx >= 0)
        {
            var enumSection = rawSyntax[braceIdx..];
            var parsed = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Match em in EnumPairRegex.Matches(enumSection))
            {
                parsed[em.Groups[2].Value] = em.Groups[1].Value;
            }
            if (parsed.Count > 0)
            {
                enumMap = parsed;
            }
        }

        if (enumMap is not null)
        {
            return (rawSyntax, SnmpDataType.Enum, enumMap);
        }

        var primaryToken = rawSyntax.Split(' ', '(')[0].Trim();
        if (textualConventions.TryGetValue(primaryToken, out var tcDef))
        {
            return (rawSyntax, tcDef.DataType, tcDef.EnumMap);
        }

        var lower = rawSyntax.ToLowerInvariant();
        if (lower.Contains("timeticks"))
        {
            return (rawSyntax, SnmpDataType.TimeTicks, null);
        }
        if (lower.Contains("truthvalue"))
        {
            return (rawSyntax, SnmpDataType.Boolean, null);
        }
        if (lower.Contains("integer") || lower.Contains("counter") || lower.Contains("gauge") || lower.Contains("unsigned"))
        {
            return (rawSyntax, SnmpDataType.Integer, null);
        }

        return (rawSyntax, SnmpDataType.String, null);
    }

    private static string? ParseUnits(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        var m = UnitsRegex.Match(body);
        return m.Success ? m.Groups[1].Value.Trim() : null;
    }

    private static string? ParseDescription(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        var m = DescriptionRegex.Match(body);
        return m.Success ? Regex.Replace(m.Groups[1].Value, @"\s+", " ").Trim() : null;
    }
}
