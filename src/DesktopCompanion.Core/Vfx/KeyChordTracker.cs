using System.Runtime.InteropServices;

namespace DesktopCompanion.Core.Vfx;

/// <summary>
/// Single observe-only key-down event captured from the low-level keyboard hook (or test harness).
/// Contains only the Win32 virtual key code, modifier states, timestamp, and injection flag;
/// no characters or typed text are ever stored or logged.
/// </summary>
public readonly record struct KeyPressSample(
    int VirtualKey,
    bool Ctrl,
    bool Alt,
    bool Shift,
    double TimestampSec,
    bool IsInjected = false);

/// <summary>
/// Result emitted when a registered single or repeated key chord matches.
/// </summary>
public readonly record struct KeyChordMatch(
    string RuleId,
    KeyChordSpec Chord,
    int PressCount,
    double TimestampSec);

/// <summary>
/// Pure deterministic state machine matching single chords (e.g. <c>Ctrl+S</c>) and
/// repeated chords within a sliding time window (e.g. <c>Ctrl+Z</c> x5 within 2.5s).
/// Hard-blocks <see cref="VirtualKeys.VkEscape"/>, ignores IME/modifier/bare typing keys,
/// and suppresses OS auto-repeat floods via inter-press debounce.
/// </summary>
public sealed class KeyChordTracker
{
    public const double DefaultMinInterPressDebounceSec = 0.045;

    private sealed class TrackedChordRule
    {
        public readonly string RuleId;
        public readonly KeyChordSpec Chord;
        public readonly int RepeatCount;
        public readonly double WithinSec;
        public readonly double[] Timestamps;
        public int Count;
        public double LastRawTimestampSec = double.NegativeInfinity;

        public TrackedChordRule(string ruleId, KeyChordSpec chord, int repeatCount, double withinSec)
        {
            RuleId = ruleId;
            Chord = chord;
            RepeatCount = Math.Max(1, repeatCount);
            WithinSec = Math.Max(0.0, withinSec);
            Timestamps = new double[RepeatCount];
        }

        public void Reset()
        {
            Count = 0;
            LastRawTimestampSec = double.NegativeInfinity;
        }
    }

    private readonly List<TrackedChordRule> _rules = new();
    private readonly double _minInterPressDebounceSec;
    private readonly bool _ignoreInjectedKeys;
    private readonly bool _requireCtrlOrAlt;

    public KeyChordTracker(
        IEnumerable<VfxRuleDefinition>? rules = null,
        double minInterPressDebounceSec = DefaultMinInterPressDebounceSec,
        bool ignoreInjectedKeys = true,
        bool requireCtrlOrAlt = true)
    {
        _minInterPressDebounceSec = double.IsFinite(minInterPressDebounceSec)
            ? Math.Clamp(minInterPressDebounceSec, 0.0, 1.0)
            : DefaultMinInterPressDebounceSec;
        _ignoreInjectedKeys = ignoreInjectedKeys;
        _requireCtrlOrAlt = requireCtrlOrAlt;

        if (rules is not null)
        {
            LoadRules(rules);
        }
    }

    public int RegisteredRuleCount => _rules.Count;

    public double MinInterPressDebounceSec => _minInterPressDebounceSec;

    public bool IgnoreInjectedKeys => _ignoreInjectedKeys;

    public bool RequireCtrlOrAlt => _requireCtrlOrAlt;

    /// <summary>
    /// Replaces the set of tracked <see cref="VfxTriggerType.KeyChord"/> rules.
    /// Any rule targeting Escape or bare unmodified keys (when <see cref="RequireCtrlOrAlt"/> is true)
    /// is safely ignored.
    /// </summary>
    public void LoadRules(IEnumerable<VfxRuleDefinition> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        _rules.Clear();

        foreach (VfxRuleDefinition rule in rules)
        {
            if (!rule.Enabled || rule.When.Type != VfxTriggerType.KeyChord)
            {
                continue;
            }

            KeyChordSpec spec;
            if (rule.When.ParsedChord.HasValue)
            {
                spec = rule.When.ParsedChord.Value;
            }
            else if (!KeyChordSpec.TryParse(rule.When.Chord, out spec, requireCtrlOrAlt: _requireCtrlOrAlt))
            {
                continue;
            }

            if (!IsChordAllowed(spec))
            {
                continue;
            }

            int repeatCount = Math.Max(1, rule.When.RepeatCount);
            double withinSec = repeatCount > 1
                ? (rule.When.WithinSec > 0.0 ? rule.When.WithinSec : 2.5)
                : 0.0;

            _rules.Add(new TrackedChordRule(rule.Id, spec, repeatCount, withinSec));
        }
    }

    /// <summary>
    /// Registers an individual chord rule programmatically (primarily for tests or dynamic bindings).
    /// Returns false if the chord is blocked (e.g. Escape or bare unmodified typing key).
    /// </summary>
    public bool TryAddRule(string ruleId, string chordGesture, int repeatCount = 1, double withinSec = 2.5)
    {
        if (string.IsNullOrWhiteSpace(ruleId))
        {
            return false;
        }

        if (!KeyChordSpec.TryParse(chordGesture, out KeyChordSpec spec, requireCtrlOrAlt: _requireCtrlOrAlt))
        {
            return false;
        }

        if (!IsChordAllowed(spec))
        {
            return false;
        }

        int clampedRepeat = Math.Max(1, repeatCount);
        double clampedWindow = clampedRepeat > 1 ? Math.Max(0.05, withinSec) : 0.0;
        _rules.Add(new TrackedChordRule(ruleId.Trim(), spec, clampedRepeat, clampedWindow));
        return true;
    }

    /// <summary>
    /// Clears all buffered repeat timestamps across all tracked chord rules (e.g., on Dormant or focus change).
    /// </summary>
    public void Reset()
    {
        for (int i = 0; i < _rules.Count; i++)
        {
            _rules[i].Reset();
        }
    }

    /// <summary>
    /// Evaluates a single key press with zero heap allocation, returning the first matching chord if any.
    /// </summary>
    public bool TryProcess(KeyPressSample sample, out KeyChordMatch match)
    {
        match = default;
        Span<KeyChordMatch> single = MemoryMarshal.CreateSpan(ref match, 1);
        int count = Process(sample, single);
        return count > 0;
    }

    /// <summary>
    /// Evaluates a single key press against all registered chord rules with zero heap allocation,
    /// writing all matches into <paramref name="destination"/> and returning the match count.
    /// </summary>
    public int Process(KeyPressSample sample, Span<KeyChordMatch> destination)
    {
        if (!double.IsFinite(sample.TimestampSec))
        {
            return 0;
        }

        if (_ignoreInjectedKeys && sample.IsInjected)
        {
            return 0;
        }

        // Escape is unconditionally hard-blocked (#8 §3.1).
        if (VirtualKeys.IsEscape(sample.VirtualKey) || VirtualKeys.IsIgnoredOrModifierOnly(sample.VirtualKey))
        {
            return 0;
        }

        // Ignore bare typing keys (and Shift-only typing keys) when Ctrl/Alt is required.
        if (_requireCtrlOrAlt && !sample.Ctrl && !sample.Alt)
        {
            return 0;
        }

        int matchedCount = 0;
        for (int i = 0; i < _rules.Count; i++)
        {
            TrackedChordRule rule = _rules[i];
            if (rule.Chord.VirtualKey != sample.VirtualKey ||
                !rule.Chord.MatchesModifiers(sample.Ctrl, sample.Alt, sample.Shift))
            {
                continue;
            }

            // Handle backwards clock jumps gracefully.
            if (sample.TimestampSec < rule.LastRawTimestampSec)
            {
                rule.Reset();
            }

            // Suppress OS auto-repeat floods by tracking gap from the previous raw press of this chord.
            double deltaSinceLastRaw = sample.TimestampSec - rule.LastRawTimestampSec;
            rule.LastRawTimestampSec = sample.TimestampSec;

            if (deltaSinceLastRaw < _minInterPressDebounceSec)
            {
                continue;
            }

            if (rule.RepeatCount <= 1)
            {
                if (matchedCount < destination.Length)
                {
                    destination[matchedCount++] = new KeyChordMatch(rule.RuleId, rule.Chord, 1, sample.TimestampSec);
                }

                continue;
            }

            // Sliding-window repeat count tracking.
            double windowStart = sample.TimestampSec - rule.WithinSec;
            int writeIdx = 0;
            for (int k = 0; k < rule.Count; k++)
            {
                double ts = rule.Timestamps[k];
                if (ts >= windowStart && ts <= sample.TimestampSec)
                {
                    rule.Timestamps[writeIdx++] = ts;
                }
            }

            if (writeIdx < rule.Timestamps.Length)
            {
                rule.Timestamps[writeIdx++] = sample.TimestampSec;
            }
            else
            {
                // Shift left and append latest timestamp.
                for (int k = 1; k < rule.Timestamps.Length; k++)
                {
                    rule.Timestamps[k - 1] = rule.Timestamps[k];
                }

                rule.Timestamps[rule.Timestamps.Length - 1] = sample.TimestampSec;
                writeIdx = rule.Timestamps.Length;
            }

            rule.Count = writeIdx;

            if (rule.Count >= rule.RepeatCount)
            {
                int triggeredCount = rule.Count;
                // Reset buffer so a subsequent press starts a fresh repeat cycle.
                rule.Count = 0;

                if (matchedCount < destination.Length)
                {
                    destination[matchedCount++] = new KeyChordMatch(
                        rule.RuleId,
                        rule.Chord,
                        triggeredCount,
                        sample.TimestampSec);
                }
            }
        }

        return matchedCount;
    }

    /// <summary>
    /// Convenience wrapper returning all chord matches for a single key press.
    /// </summary>
    public IReadOnlyList<KeyChordMatch> Process(KeyPressSample sample)
    {
        if (_rules.Count == 0)
        {
            return Array.Empty<KeyChordMatch>();
        }

        var buffer = new KeyChordMatch[_rules.Count];
        int count = Process(sample, buffer);
        if (count == 0)
        {
            return Array.Empty<KeyChordMatch>();
        }

        if (count == buffer.Length)
        {
            return buffer;
        }

        var list = new KeyChordMatch[count];
        Array.Copy(buffer, list, count);
        return list;
    }

    private bool IsChordAllowed(KeyChordSpec spec)
    {
        if (VirtualKeys.IsEscape(spec.VirtualKey) || VirtualKeys.IsIgnoredOrModifierOnly(spec.VirtualKey))
        {
            return false;
        }

        if (_requireCtrlOrAlt && !spec.Ctrl && !spec.Alt)
        {
            return false;
        }

        return true;
    }
}
