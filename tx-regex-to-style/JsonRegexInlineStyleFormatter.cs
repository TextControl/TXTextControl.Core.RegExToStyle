using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using TXTextControl;

public sealed class JsonRegexInlineStyleFormatter
{
    // ----------------------------
    // JSON Models
    // ----------------------------

    public sealed class Config
    {
        [JsonPropertyName("options")]
        public FormatterOptions Options { get; set; } = new();

        [JsonPropertyName("styles")]
        public List<InlineStyleDefinition> Styles { get; set; } = new();

        [JsonPropertyName("rules")]
        public List<RuleDefinition> Rules { get; set; } = new();
    }

    public sealed class FormatterOptions
    {
        [JsonPropertyName("ignoreCase")]
        public bool IgnoreCase { get; set; } = true;

        [JsonPropertyName("multiline")]
        public bool Multiline { get; set; } = true;

        [JsonPropertyName("applyBackToFront")]
        public bool ApplyBackToFront { get; set; } = true;

        [JsonPropertyName("resolveOverlaps")]
        public bool ResolveOverlaps { get; set; } = true;
    }

    public sealed class InlineStyleDefinition
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        // Keep this intentionally small for a blog sample.
        [JsonPropertyName("bold")]
        public bool? Bold { get; set; }

        [JsonPropertyName("italic")]
        public bool? Italic { get; set; }

        [JsonPropertyName("fontName")]
        public string? FontName { get; set; }

        [JsonPropertyName("foreColor")]
        public string? ForeColor { get; set; } // "#RRGGBB"

        [JsonPropertyName("textBackColor")]
        public string? TextBackColor { get; set; } // "#RRGGBB"

        [JsonPropertyName("underline")]
        public string? Underline { get; set; } // "None", "Single"

        [JsonPropertyName("fontSize")]
        public int? FontSize { get; set; }
    }

    public sealed class RuleDefinition
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        [JsonPropertyName("pattern")]
        public string Pattern { get; set; } = "";

        [JsonPropertyName("inlineStyleName")]
        public string InlineStyleName { get; set; } = "";

        [JsonPropertyName("applyGroup1Only")]
        public bool ApplyGroup1Only { get; set; } = false;

        [JsonPropertyName("priority")]
        public int Priority { get; set; } = 0;
    }

    // ----------------------------
    // Public API
    // ----------------------------

    public Config LoadConfig(string jsonPath)
    {
        if (string.IsNullOrWhiteSpace(jsonPath))
            throw new ArgumentException("JSON path is required.", nameof(jsonPath));

        if (!File.Exists(jsonPath))
            throw new FileNotFoundException("Rules JSON file not found.", jsonPath);

        var json = File.ReadAllText(jsonPath);

        var config = JsonSerializer.Deserialize<Config>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });

        if (config == null)
            throw new InvalidOperationException("Could not deserialize JSON configuration.");

        return config;
    }

    public int Apply(ServerTextControl tx, string jsonPath)
    {
        var config = LoadConfig(jsonPath);
        return Apply(tx, config);
    }

    public int Apply(ServerTextControl tx, Config config)
    {
        if (tx == null) throw new ArgumentNullException(nameof(tx));
        if (config == null) throw new ArgumentNullException(nameof(config));

        EnsureInlineStyles(tx, config.Styles);
        return ApplyRulesParagraphBased(tx, config.Options, config.Rules);
    }

    // ----------------------------
    // InlineStyle creation / setup
    // ----------------------------

    private static void EnsureInlineStyles(ServerTextControl tx, List<InlineStyleDefinition> styles)
    {
        if (styles == null || styles.Count == 0) return;

        foreach (var def in styles)
        {
            if (string.IsNullOrWhiteSpace(def.Name))
                continue;

            var existing = FindInlineStyle(tx, def.Name);
            if (existing != null)
                continue;

            var style = new InlineStyle(def.Name);
            ApplyStyleDefinition(style, def);
            tx.InlineStyles.Add(style);
        }
    }

    private static InlineStyle? FindInlineStyle(ServerTextControl tx, string styleName)
    {
        foreach (InlineStyle s in tx.InlineStyles)
        {
            if (string.Equals(s.Name, styleName, StringComparison.Ordinal))
                return s;
        }
        return null;
    }

    private static void ApplyStyleDefinition(InlineStyle style, InlineStyleDefinition def)
    {
        if (def.Bold.HasValue) style.Bold = def.Bold.Value;

        if (def.Italic.HasValue) style.Italic = def.Italic.Value;

        if (def.FontSize.HasValue) style.FontSize = def.FontSize.Value;

        if (!string.IsNullOrWhiteSpace(def.FontName))
            style.FontName = def.FontName;

        if (!string.IsNullOrWhiteSpace(def.ForeColor))
            style.ForeColor = ParseHexColor(def.ForeColor);

        if (!string.IsNullOrWhiteSpace(def.TextBackColor))
            style.TextBackColor = ParseHexColor(def.TextBackColor);

        if (!string.IsNullOrWhiteSpace(def.Underline))
        {
            style.Underline = def.Underline.Equals("Single", StringComparison.OrdinalIgnoreCase)
                ? FontUnderlineStyle.Single
                : FontUnderlineStyle.None;
        }
    }

    private static System.Drawing.Color ParseHexColor(string value)
    {
        value = value.Trim();
        if (value.StartsWith("#")) value = value.Substring(1);

        if (value.Length != 6)
            throw new FormatException($"Invalid color value '{value}'. Expected 6-digit hex (RRGGBB).");

        int r = Convert.ToInt32(value.Substring(0, 2), 16);
        int g = Convert.ToInt32(value.Substring(2, 2), 16);
        int b = Convert.ToInt32(value.Substring(4, 2), 16);

        return System.Drawing.Color.FromArgb(r, g, b);
    }

    // ----------------------------
    // Rule execution (paragraph-based to avoid offset drift)
    // ----------------------------

    private static int ApplyRulesParagraphBased(ServerTextControl tx, FormatterOptions options, List<RuleDefinition> rules)
    {
        if (rules == null || rules.Count == 0) return 0;

        var rxOptions = RegexOptions.Compiled;
        if (options.IgnoreCase) rxOptions |= RegexOptions.IgnoreCase;
        if (options.Multiline) rxOptions |= RegexOptions.Multiline;

        var compiled = rules
            .Where(r => !string.IsNullOrWhiteSpace(r.Pattern) && !string.IsNullOrWhiteSpace(r.InlineStyleName))
            .Select(r => (Rule: r, Rx: new Regex(r.Pattern, rxOptions)))
            .ToList();

        if (compiled.Count == 0) return 0;

        var hits = new List<Hit>();

        foreach (Paragraph p in tx.Paragraphs)
        {
            string pText = p.Text ?? string.Empty;
            if (pText.Length == 0) continue;

            foreach (var item in compiled)
            {
                foreach (Match m in item.Rx.Matches(pText))
                {
                    if (!m.Success) continue;

                    if (item.Rule.ApplyGroup1Only)
                    {
                        if (m.Groups.Count < 2 || !m.Groups[1].Success || m.Groups[1].Length == 0)
                            continue;

                        hits.Add(new Hit(
                            Start: p.Start + m.Groups[1].Index - 1,
                            Length: m.Groups[1].Length,
                            StyleName: item.Rule.InlineStyleName,
                            Priority: item.Rule.Priority));
                    }
                    else
                    {
                        if (m.Length == 0) continue;

                        hits.Add(new Hit(
                            Start: p.Start + m.Index - 1,
                            Length: m.Length,
                            StyleName: item.Rule.InlineStyleName,
                            Priority: item.Rule.Priority));
                    }
                }
            }
        }

        if (hits.Count == 0) return 0;

        IEnumerable<Hit> finalHits = options.ResolveOverlaps ? ResolveOverlaps(hits) : hits;

        var ordered = options.ApplyBackToFront
            ? finalHits.OrderByDescending(h => h.Start).ThenByDescending(h => h.Length)
            : finalHits.OrderBy(h => h.Start).ThenByDescending(h => h.Length);

        int applied = 0;

        foreach (var h in ordered)
        {
            tx.Selection.Start = h.Start;
            tx.Selection.Length = h.Length;

            // Apply InlineStyle by name
            tx.Selection.FormattingStyle = h.StyleName;

            applied++;
        }

        tx.Selection.Length = 0;
        return applied;
    }

    private readonly record struct Hit(int Start, int Length, string StyleName, int Priority);

    private static IEnumerable<Hit> ResolveOverlaps(List<Hit> hits)
    {
        // Deterministic: earlier start wins; within same region, higher priority, then longer.
        var sorted = hits
            .OrderBy(h => h.Start)
            .ThenByDescending(h => h.Priority)
            .ThenByDescending(h => h.Length)
            .ToList();

        var accepted = new List<Hit>();
        int currentEnd = -1;

        foreach (var h in sorted)
        {
            int end = h.Start + h.Length;
            if (h.Start >= currentEnd)
            {
                accepted.Add(h);
                currentEnd = end;
            }
        }

        return accepted;
    }
}
