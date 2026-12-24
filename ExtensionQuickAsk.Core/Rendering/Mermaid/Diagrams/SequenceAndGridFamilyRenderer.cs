using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ExtensionQuickAsk.Core.Charts;

namespace ExtensionQuickAsk.Core.Rendering.Mermaid;

/// <summary>
/// Parsers and Fluent Direct2D renderers for Family D (sequenceDiagram, gitGraph, block, packet,
/// kanban, C4, eventmodeling, railroad) and Family H (ZenUML lowered into SequenceDiagramModel)
/// (Spec §5.3).
/// </summary>
public static partial class SequenceAndGridFamilyRenderer
{
    public static MermaidDiagramCanvasOutput ParseAndRender(
        MermaidDetectionResult detection,
        MermaidFluentTheme theme,
        float dpiScale = 2.0f)
    {
        return detection.CanonicalType switch
        {
            "sequenceDiagram" => RenderSequence(ParseSequenceDiagram(detection.BodyWithoutDirectivesAndAcc, detection.Config), theme, detection.Config, dpiScale),
            "zenuml" => RenderSequence(ParseZenUmlToSequence(detection.BodyWithoutDirectivesAndAcc, detection.Config), theme, detection.Config, dpiScale),
            "gitGraph" => RenderGitGraph(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, theme, dpiScale),
            "block" => RenderBlockDiagram(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, theme, dpiScale),
            "packet" => RenderPacketDiagram(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, theme, dpiScale),
            "kanban" => RenderKanbanDiagram(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, theme, dpiScale),
            "c4" => RenderC4Diagram(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, theme, dpiScale),
            "eventmodeling" => RenderEventModeling(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, theme, dpiScale),
            "railroad" => RenderRailroadDiagram(detection.BodyWithoutDirectivesAndAcc, detection.Config.Title, theme, dpiScale),
            _ => throw new MermaidParseException(1, $"Unsupported sequence/grid diagram type '{detection.CanonicalType}'."),
        };
    }

    // =========================================================================
    // 1. Sequence Diagram + Family H ZenUML Unified Model & Renderer
    // =========================================================================

    public sealed record SeqParticipant(string Id, string Label, bool IsActor, string? BoxTitle = null, string? Stereotype = null);

    public enum SeqArrowKind
    {
        SolidArrow,       // ->>
        DottedArrow,      // -->>
        SolidLine,        // ->
        DottedLine,       // -->
        SolidCross,       // -x
        DottedCross,      // --x
        SolidAsync,       // -)
        DottedAsync,      // --)
    }

    public abstract record SeqEvent;

    public sealed record SeqMessageEvent(
        string FromId,
        string ToId,
        string Label,
        SeqArrowKind Arrow,
        bool ActivateTarget,
        bool DeactivateSource) : SeqEvent;

    public sealed record SeqNoteEvent(string Position, string FirstId, string? SecondId, string Text) : SeqEvent;

    public sealed record SeqActivationEvent(string ParticipantId, bool Activate) : SeqEvent;

    public sealed record SeqBlockStartEvent(string Kind, string Label) : SeqEvent;

    public sealed record SeqBlockDividerEvent(string Kind, string Label) : SeqEvent;

    public sealed record SeqBlockEndEvent() : SeqEvent;

    public sealed record SequenceDiagramModel(
        string? Title,
        bool AutoNumber,
        bool MirrorActors,
        IReadOnlyList<SeqParticipant> Participants,
        IReadOnlyList<SeqEvent> Events);

    public static SequenceDiagramModel ParseSequenceDiagram(string body, SanitizedMermaidConfig config)
    {
        var participants = new Dictionary<string, SeqParticipant>(StringComparer.Ordinal);
        var order = new List<string>();
        var events = new List<SeqEvent>();
        var autoNumber = false;
        var mirrorActors = true;
        var title = config.Title;

        if (config.DiagramOptions.TryGetValue("sequence", out var seqOpts))
        {
            if (seqOpts.TryGetValue("showSequenceNumbers", out var ssn) && ssn is bool sb)
            {
                autoNumber = sb;
            }

            if (seqOpts.TryGetValue("mirrorActors", out var ma) && ma is bool mb)
            {
                mirrorActors = mb;
            }
        }

        string? currentBox = null;
        var openBlocks = 0;
        var headerSeen = false;

        void EnsureParticipant(string id, string? label = null, bool isActor = false, string? stereo = null)
        {
            if (!participants.TryGetValue(id, out var existing))
            {
                participants[id] = new SeqParticipant(id, label ?? id, isActor, currentBox, stereo);
                order.Add(id);
            }
            else if (label is not null || isActor || stereo is not null)
            {
                participants[id] = existing with
                {
                    Label = label ?? existing.Label,
                    IsActor = existing.IsActor || isActor,
                    Stereotype = stereo ?? existing.Stereotype,
                };
            }
        }

        var lines = body.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith("%%", StringComparison.Ordinal))
            {
                continue;
            }

            if (!headerSeen && line.StartsWith("sequenceDiagram", StringComparison.OrdinalIgnoreCase))
            {
                headerSeen = true;
                continue;
            }

            if (line.StartsWith("title", StringComparison.OrdinalIgnoreCase) &&
                (line.Length == 5 || line[5] is ' ' or ':'))
            {
                title = line[5..].TrimStart(':', ' ').Trim();
                continue;
            }

            if (string.Equals(line, "autonumber", StringComparison.OrdinalIgnoreCase))
            {
                autoNumber = true;
                continue;
            }

            if (line.StartsWith("box ", StringComparison.OrdinalIgnoreCase) || string.Equals(line, "box", StringComparison.OrdinalIgnoreCase))
            {
                currentBox = line.Length > 3 ? line[3..].Trim() : string.Empty;
                continue;
            }

            if (string.Equals(line, "end", StringComparison.OrdinalIgnoreCase))
            {
                if (currentBox is not null && openBlocks == 0)
                {
                    currentBox = null;
                }
                else if (openBlocks > 0)
                {
                    openBlocks--;
                    events.Add(new SeqBlockEndEvent());
                }

                continue;
            }

            var partMatch = SeqParticipantRegex().Match(line);
            if (partMatch.Success)
            {
                var kind = partMatch.Groups[1].Value;
                var pid = partMatch.Groups[2].Value.Trim();
                var alias = partMatch.Groups[3].Success ? partMatch.Groups[3].Value.Trim() : pid;
                EnsureParticipant(pid, alias, isActor: string.Equals(kind, "actor", StringComparison.OrdinalIgnoreCase));
                continue;
            }

            if (line.StartsWith("activate ", StringComparison.OrdinalIgnoreCase))
            {
                var pid = line["activate ".Length..].Trim();
                EnsureParticipant(pid);
                events.Add(new SeqActivationEvent(pid, true));
                continue;
            }

            if (line.StartsWith("deactivate ", StringComparison.OrdinalIgnoreCase))
            {
                var pid = line["deactivate ".Length..].Trim();
                EnsureParticipant(pid);
                events.Add(new SeqActivationEvent(pid, false));
                continue;
            }

            var noteMatch = SeqNoteRegex().Match(line);
            if (noteMatch.Success)
            {
                var pos = noteMatch.Groups[1].Value.Trim().ToLowerInvariant();
                var p1 = noteMatch.Groups[2].Value.Trim();
                var p2 = noteMatch.Groups[3].Success ? noteMatch.Groups[3].Value.Trim() : null;
                var txt = noteMatch.Groups[4].Value.Trim();
                EnsureParticipant(p1);
                if (!string.IsNullOrEmpty(p2))
                {
                    EnsureParticipant(p2);
                }

                events.Add(new SeqNoteEvent(pos, p1, p2, txt));
                continue;
            }

            var blockStart = SeqBlockStartRegex().Match(line);
            if (blockStart.Success)
            {
                openBlocks++;
                events.Add(new SeqBlockStartEvent(blockStart.Groups[1].Value.ToLowerInvariant(), blockStart.Groups[2].Value.Trim()));
                continue;
            }

            var blockDiv = SeqBlockDividerRegex().Match(line);
            if (blockDiv.Success)
            {
                events.Add(new SeqBlockDividerEvent(blockDiv.Groups[1].Value.ToLowerInvariant(), blockDiv.Groups[2].Value.Trim()));
                continue;
            }

            // Detect malformed triple arrow like -->>> or ->>> in strict mode so L11 lenient mode kicks in
            if (line.Contains("->>>", StringComparison.Ordinal))
            {
                throw new MermaidParseException(i + 1, "Invalid sequence diagram arrow '->>>'.");
            }

            var msgMatch = SeqMessageRegex().Match(line);
            if (msgMatch.Success)
            {
                var from = msgMatch.Groups[1].Value.Trim();
                var arrowRaw = msgMatch.Groups[2].Value;
                var actMod = msgMatch.Groups[3].Value;
                var to = msgMatch.Groups[4].Value.Trim();
                var msgText = msgMatch.Groups[5].Success ? msgMatch.Groups[5].Value.Trim() : string.Empty;

                EnsureParticipant(from);
                EnsureParticipant(to);
                var arrowKind = arrowRaw switch
                {
                    "->>" => SeqArrowKind.SolidArrow,
                    "-->>" => SeqArrowKind.DottedArrow,
                    "->" => SeqArrowKind.SolidLine,
                    "-->" => SeqArrowKind.DottedLine,
                    "-x" => SeqArrowKind.SolidCross,
                    "--x" => SeqArrowKind.DottedCross,
                    "-)" => SeqArrowKind.SolidAsync,
                    "--)" => SeqArrowKind.DottedAsync,
                    _ => SeqArrowKind.SolidArrow,
                };
                events.Add(new SeqMessageEvent(
                    from,
                    to,
                    msgText,
                    arrowKind,
                    ActivateTarget: actMod == "+",
                    DeactivateSource: actMod == "-"));
                continue;
            }

            if (line.StartsWith("create ", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("destroy ", StringComparison.OrdinalIgnoreCase))
            {
                var rest = line[(line.IndexOf(' ') + 1)..].Trim();
                var pMatch = SeqParticipantRegex().Match(rest);
                if (pMatch.Success)
                {
                    var pid = pMatch.Groups[2].Value.Trim();
                    var alias = pMatch.Groups[3].Success ? pMatch.Groups[3].Value.Trim() : pid;
                    EnsureParticipant(pid, alias, isActor: string.Equals(pMatch.Groups[1].Value, "actor", StringComparison.OrdinalIgnoreCase));
                }

                continue;
            }
        }

        if (openBlocks > 0)
        {
            throw new MermaidParseException(lines.Length, $"Unclosed sequence diagram block ({openBlocks} missing 'end').");
        }

        if (order.Count == 0)
        {
            throw new MermaidParseException(1, "No participants or messages found in sequenceDiagram.");
        }

        return new SequenceDiagramModel(title, autoNumber, mirrorActors, order.Select(id => participants[id]).ToList(), events);
    }

    /// <summary>
    /// Family H: Recursive-descent ZenUML parser lowering code-like DSL into <see cref="SequenceDiagramModel"/>.
    /// Supports @Actor/@Boundary/@Control/@Entity/@Database, group, A->B.method(args) { ... },
    /// if/else if/else, while/for/forEach, try/catch/finally, par, opt, new Obj(), return.
    /// </summary>
    public static SequenceDiagramModel ParseZenUmlToSequence(string body, SanitizedMermaidConfig config)
    {
        var participants = new Dictionary<string, SeqParticipant>(StringComparer.Ordinal);
        var order = new List<string>();
        var events = new List<SeqEvent>();
        var title = config.Title;

        void Ensure(string id, bool isActor = false, string? stereo = null, string? box = null)
        {
            var clean = Unquote(id).Trim();
            if (clean.Length == 0)
            {
                return;
            }

            if (!participants.TryGetValue(clean, out var ex))
            {
                participants[clean] = new SeqParticipant(clean, clean, isActor, box, stereo);
                order.Add(clean);
            }
            else if (isActor || stereo is not null || box is not null)
            {
                participants[clean] = ex with
                {
                    IsActor = ex.IsActor || isActor,
                    Stereotype = stereo ?? ex.Stereotype,
                    BoxTitle = box ?? ex.BoxTitle,
                };
            }
        }

        var lines = body.Split('\n');
        var callerStack = new Stack<string>();
        var blockStack = new Stack<(string Kind, string? CalleeToDeactivate, string? CallerForReturn)>();
        string? currentGroup = null;
        var headerSeen = false;

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal) || line.StartsWith("%%", StringComparison.Ordinal))
            {
                continue;
            }

            if (!headerSeen && line.StartsWith("zenuml", StringComparison.OrdinalIgnoreCase))
            {
                headerSeen = true;
                continue;
            }

            if (line.StartsWith("title ", StringComparison.OrdinalIgnoreCase))
            {
                title = line["title ".Length..].Trim();
                continue;
            }

            // Closing brace possibly followed by else / else if / catch / finally
            if (line.StartsWith('}'))
            {
                var afterBrace = line[1..].Trim();
                if (afterBrace.StartsWith("else if", StringComparison.OrdinalIgnoreCase) ||
                    afterBrace.StartsWith("else", StringComparison.OrdinalIgnoreCase) ||
                    afterBrace.StartsWith("catch", StringComparison.OrdinalIgnoreCase) ||
                    afterBrace.StartsWith("finally", StringComparison.OrdinalIgnoreCase))
                {
                    var divLabel = afterBrace.TrimEnd('{').Trim();
                    var divKind = divLabel.StartsWith("catch", StringComparison.OrdinalIgnoreCase)
                        ? "catch"
                        : divLabel.StartsWith("finally", StringComparison.OrdinalIgnoreCase)
                            ? "finally"
                            : "else";
                    events.Add(new SeqBlockDividerEvent(divKind, divLabel));
                    continue;
                }

                if (blockStack.Count > 0)
                {
                    var top = blockStack.Pop();
                    if (top.Kind == "group")
                    {
                        currentGroup = null;
                    }
                    else if (top.Kind == "call")
                    {
                        if (!string.IsNullOrEmpty(top.CalleeToDeactivate))
                        {
                            events.Add(new SeqActivationEvent(top.CalleeToDeactivate, false));
                        }

                        if (callerStack.Count > 0)
                        {
                            callerStack.Pop();
                        }
                    }
                    else
                    {
                        events.Add(new SeqBlockEndEvent());
                    }
                }

                continue;
            }

            // @Actor User / @Boundary CmdPal / @Database DB
            var stereoMatch = ZenStereotypeRegex().Match(line);
            if (stereoMatch.Success)
            {
                var st = stereoMatch.Groups[1].Value;
                var pid = Unquote(stereoMatch.Groups[2].Value);
                Ensure(pid, isActor: string.Equals(st, "Actor", StringComparison.OrdinalIgnoreCase), stereo: $"<<{st}>>", box: currentGroup);
                continue;
            }

            // group Name {
            if (line.StartsWith("group ", StringComparison.OrdinalIgnoreCase))
            {
                currentGroup = line["group ".Length..].TrimEnd('{').Trim();
                if (line.EndsWith('{'))
                {
                    blockStack.Push(("group", null, null));
                }

                continue;
            }

            // Control blocks: if (...) {, while (...) {, for (...) {, try {, par {, opt {
            var ctrlMatch = ZenControlRegex().Match(line);
            if (ctrlMatch.Success)
            {
                var kw = ctrlMatch.Groups[1].Value.ToLowerInvariant();
                var cond = ctrlMatch.Groups[2].Value.Trim().TrimEnd('{').Trim().Trim('(', ')').Trim();
                var mappedKind = kw switch
                {
                    "if" => "alt",
                    "while" or "for" or "foreach" => "loop",
                    "try" => "critical",
                    "par" => "par",
                    _ => "opt",
                };
                events.Add(new SeqBlockStartEvent(mappedKind, cond));
                if (line.EndsWith('{'))
                {
                    blockStack.Push((mappedKind, null, null));
                }

                continue;
            }

            // return expr
            if (line.StartsWith("return", StringComparison.OrdinalIgnoreCase) &&
                (line.Length == 6 || line[6] is ' ' or ';'))
            {
                var retExpr = line.Length > 6 ? line[6..].Trim().TrimEnd(';') : "return";
                var from = callerStack.Count > 0 ? callerStack.Peek() : (order.Count > 0 ? order[^1] : "Service");
                var to = callerStack.Count > 1 ? callerStack.ElementAt(1) : (order.Count > 0 ? order[0] : "Client");
                Ensure(from);
                Ensure(to);
                events.Add(new SeqMessageEvent(from, to, retExpr, SeqArrowKind.DottedArrow, false, false));
                continue;
            }

            // Async message: A->B: message  OR  Sync call: A->B.method(args) {
            var opensBlock = line.EndsWith('{');
            var cleanLine = line.TrimEnd('{', ';').Trim();

            var syncMatch = ZenCallRegex().Match(cleanLine);
            if (syncMatch.Success)
            {
                var from = syncMatch.Groups[1].Success && !string.IsNullOrWhiteSpace(syncMatch.Groups[1].Value)
                    ? syncMatch.Groups[1].Value.Trim()
                    : (callerStack.Count > 0 ? callerStack.Peek() : (order.Count > 0 ? order[0] : "Client"));
                var to = syncMatch.Groups[2].Value.Trim();
                var method = syncMatch.Groups[3].Value.Trim();

                Ensure(from);
                Ensure(to);
                if (callerStack.Count == 0)
                {
                    callerStack.Push(from);
                }

                events.Add(new SeqMessageEvent(from, to, method, SeqArrowKind.SolidArrow, ActivateTarget: opensBlock, DeactivateSource: false));
                if (opensBlock)
                {
                    callerStack.Push(to);
                    blockStack.Push(("call", to, from));
                }

                continue;
            }

            var asyncMatch = ZenAsyncRegex().Match(cleanLine);
            if (asyncMatch.Success)
            {
                var from = asyncMatch.Groups[1].Value.Trim();
                var to = asyncMatch.Groups[2].Value.Trim();
                var msg = asyncMatch.Groups[3].Value.Trim();
                Ensure(from);
                Ensure(to);
                events.Add(new SeqMessageEvent(from, to, msg, SeqArrowKind.SolidAsync, false, false));
                continue;
            }

            // `new Foo(args)`
            var newMatch = ZenNewRegex().Match(cleanLine);
            if (newMatch.Success)
            {
                var to = newMatch.Groups[1].Value.Trim();
                var from = callerStack.Count > 0 ? callerStack.Peek() : (order.Count > 0 ? order[0] : "Client");
                Ensure(from);
                Ensure(to);
                events.Add(new SeqMessageEvent(from, to, $"<<create>> {cleanLine}", SeqArrowKind.DottedArrow, false, false));
            }
        }

        // Auto-close any remaining open ZenUML blocks
        while (blockStack.Count > 0)
        {
            var top = blockStack.Pop();
            if (top.Kind != "group" && top.Kind != "call")
            {
                events.Add(new SeqBlockEndEvent());
            }
        }

        if (order.Count == 0)
        {
            throw new MermaidParseException(1, "No participants or interactions found in zenuml diagram.");
        }

        return new SequenceDiagramModel(title, AutoNumber: false, MirrorActors: true, order.Select(id => participants[id]).ToList(), events);
    }

    private static MermaidDiagramCanvasOutput RenderSequence(
        SequenceDiagramModel model,
        MermaidFluentTheme theme,
        SanitizedMermaidConfig config,
        float dpiScale)
    {
        var baseFont = new ChartFont("Segoe UI", theme.BaseFontSize, Bold: false);
        var boldFont = new ChartFont("Segoe UI", theme.BaseFontSize, Bold: true);
        var smallFont = new ChartFont("Segoe UI", Math.Max(10f, theme.BaseFontSize - 1.5f), Bold: false);
        var titleFont = new ChartFont("Segoe UI", theme.BaseFontSize + 2.5f, Bold: true);

        var pCount = model.Participants.Count;
        var pWidths = new float[pCount];
        var pIndex = new Dictionary<string, int>(pCount, StringComparer.Ordinal);
        var msgLabels = new List<PreparedMermaidLabel?>();

        using (var measure = DiagramCanvasFactory.CreateDiagramCanvas(600, 120, 1.0f))
        {
            for (var i = 0; i < pCount; i++)
            {
                var p = model.Participants[i];
                pIndex[p.Id] = i;
                var lbl = MermaidLabelRenderer.Prepare(measure, p.Label, boldFont, 150f);
                pWidths[i] = Math.Max(104f, lbl.Width + 28f);
            }

            foreach (var ev in model.Events)
            {
                if (ev is SeqMessageEvent m)
                {
                    msgLabels.Add(MermaidLabelRenderer.Prepare(measure, m.Label, smallFont, 210f));
                }
                else if (ev is SeqNoteEvent n)
                {
                    msgLabels.Add(MermaidLabelRenderer.Prepare(measure, n.Text, smallFont, 190f));
                }
                else
                {
                    msgLabels.Add(null);
                }
            }
        }

        // Compute horizontal column centers ensuring enough room for adjacent messages
        var colGap = 44f;
        var colX = new float[pCount];
        var cursorX = 32f;
        for (var i = 0; i < pCount; i++)
        {
            var minGap = colGap;
            if (i > 0)
            {
                // Expand gap if long messages span between i-1 and i
                for (var eIdx = 0; eIdx < model.Events.Count; eIdx++)
                {
                    if (model.Events[eIdx] is SeqMessageEvent m && msgLabels[eIdx] is { } ml)
                    {
                        var fi = pIndex[m.FromId];
                        var ti = pIndex[m.ToId];
                        if (Math.Min(fi, ti) == i - 1 && Math.Max(fi, ti) == i)
                        {
                            var needed = ml.Width + 36f - ((pWidths[i - 1] + pWidths[i]) * 0.5f);
                            minGap = Math.Max(minGap, needed);
                        }
                    }
                }
            }

            if (i == 0)
            {
                colX[i] = cursorX + (pWidths[i] * 0.5f);
            }
            else
            {
                colX[i] = colX[i - 1] + (pWidths[i - 1] * 0.5f) + minGap + (pWidths[i] * 0.5f);
            }
        }

        var totalW = Math.Max(260f, colX[^1] + (pWidths[^1] * 0.5f) + 64f);
        var titleH = string.IsNullOrWhiteSpace(model.Title) ? 0f : 32f;
        var headerTop = 20f + titleH;
        var headerH = model.Participants.Any(static p => p.IsActor) ? 62f : 42f;
        var y = headerTop + headerH + 22f;

        // First pass: calculate vertical Y coordinates of every event + active block frames
        var eventY = new float[model.Events.Count];
        var blockFrames = new List<(string Kind, string Label, float Top, float Bottom, int Depth, List<(string Kind, string Label, float Y)> Dividers)>();
        var openFrameStack = new Stack<int>();

        for (var i = 0; i < model.Events.Count; i++)
        {
            var ev = model.Events[i];
            eventY[i] = y;
            switch (ev)
            {
                case SeqMessageEvent m:
                    var ml = msgLabels[i];
                    var selfLoop = string.Equals(m.FromId, m.ToId, StringComparison.Ordinal);
                    y += Math.Max(selfLoop ? 54f : 42f, (ml?.Height ?? 16f) + (selfLoop ? 34f : 26f));
                    break;
                case SeqNoteEvent:
                    var nl = msgLabels[i];
                    y += Math.Max(40f, (nl?.Height ?? 18f) + 26f);
                    break;
                case SeqBlockStartEvent bs:
                    var idx = blockFrames.Count;
                    blockFrames.Add((bs.Kind, bs.Label, y - 6f, y + 32f, openFrameStack.Count, []));
                    openFrameStack.Push(idx);
                    y += 30f;
                    break;
                case SeqBlockDividerEvent bd:
                    if (openFrameStack.Count > 0)
                    {
                        blockFrames[openFrameStack.Peek()].Dividers.Add((bd.Kind, bd.Label, y));
                    }

                    y += 28f;
                    break;
                case SeqBlockEndEvent:
                    if (openFrameStack.Count > 0)
                    {
                        var topIdx = openFrameStack.Pop();
                        var f = blockFrames[topIdx];
                        blockFrames[topIdx] = f with { Bottom = y + 6f };
                    }

                    y += 18f;
                    break;
            }
        }

        // Close any unclosed frames defensively
        while (openFrameStack.Count > 0)
        {
            var topIdx = openFrameStack.Pop();
            var f = blockFrames[topIdx];
            blockFrames[topIdx] = f with { Bottom = y + 6f };
        }

        var lifelineBottom = y + 14f;
        var totalH = lifelineBottom + (model.MirrorActors ? headerH + 22f : 22f);

        var (scale, outW, outH) = FitCanvasSize(totalW, totalH);
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(outW, outH, dpiScale);
        canvas.Clear(theme.CanvasBackground);
        canvas.Save();
        if (scale < 0.999f)
        {
            canvas.Scale(scale, scale);
        }

        if (!string.IsNullOrWhiteSpace(model.Title))
        {
            canvas.DrawText(model.Title!, totalW * 0.5f, 12f, titleFont, theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Top);
        }

        // Draw lifelines
        var lifelineStroke = new ChartStrokeStyle(theme.SubgraphStroke, 1.25f, [4f, 4f]);
        for (var i = 0; i < pCount; i++)
        {
            canvas.DrawLine(new ChartPoint(colX[i], headerTop + headerH), new ChartPoint(colX[i], lifelineBottom), lifelineStroke);
        }

        // Draw combined fragments (loop / alt / opt / par / critical / rect)
        foreach (var frame in blockFrames)
        {
            var inset = 14f + (frame.Depth * 8f);
            var rect = new ChartRect(inset, frame.Top, totalW - (inset * 2f), Math.Max(30f, frame.Bottom - frame.Top));
            var frameFill = frame.Kind == "rect"
                ? MermaidFluentTheme.Blend(theme.PrimaryAccent, theme.CanvasBackground, 0.85f)
                : theme.SubgraphFill;
            canvas.FillRoundedRect(rect, ChartCornerRadius.Uniform(theme.GroupCornerRadius), frameFill);
            canvas.StrokeRoundedRect(rect, ChartCornerRadius.Uniform(theme.GroupCornerRadius), new ChartStrokeStyle(theme.SubgraphStroke, 1.2f));

            // Pentagon-like Fluent header badge
            var tagText = frame.Kind.ToUpperInvariant();
            var tagW = Math.Max(46f, (tagText.Length * 7.5f) + 16f);
            var tagRect = new ChartRect(rect.Left, rect.Top, tagW, 20f);
            canvas.FillRoundedRect(tagRect, ChartCornerRadius.Uniform(4f), theme.PrimaryFill);
            canvas.StrokeRoundedRect(tagRect, ChartCornerRadius.Uniform(4f), new ChartStrokeStyle(theme.PrimaryStroke, 1.1f));
            canvas.DrawText(tagText, tagRect.CenterX, tagRect.CenterY, new ChartFont("Segoe UI", 10.5f, Bold: true), theme.PrimaryText, ChartTextAlign.Center, ChartVerticalAlign.Middle);

            if (!string.IsNullOrWhiteSpace(frame.Label))
            {
                canvas.DrawText($"[{frame.Label}]", tagRect.Right + 8f, tagRect.CenterY, smallFont, theme.TextSecondary, ChartTextAlign.Left, ChartVerticalAlign.Middle);
            }

            foreach (var div in frame.Dividers)
            {
                canvas.DrawLine(new ChartPoint(rect.Left, div.Y), new ChartPoint(rect.Right, div.Y), new ChartStrokeStyle(theme.SubgraphStroke, 1.1f, [4f, 3f]));
                var dTxt = string.IsNullOrWhiteSpace(div.Label) ? $"[{div.Kind}]" : $"[{div.Kind}: {div.Label}]";
                canvas.DrawText(dTxt, rect.Left + 8f, div.Y + 4f, smallFont, theme.TextSecondary, ChartTextAlign.Left, ChartVerticalAlign.Top);
            }
        }

        // Draw activation bars
        var activeStarts = new Dictionary<int, Stack<float>>();
        void PushActivation(int pi, float startY)
        {
            if (!activeStarts.TryGetValue(pi, out var stack))
            {
                stack = new Stack<float>();
                activeStarts[pi] = stack;
            }

            stack.Push(startY);
        }

        void PopActivation(int pi, float endY)
        {
            if (activeStarts.TryGetValue(pi, out var stack) && stack.Count > 0)
            {
                var startY = stack.Pop();
                var depthOffset = stack.Count * 4f;
                var bar = new ChartRect(colX[pi] - 5f + depthOffset, startY, 10f, Math.Max(14f, endY - startY));
                canvas.FillRoundedRect(bar, ChartCornerRadius.Uniform(2f), theme.PrimaryFill);
                canvas.StrokeRoundedRect(bar, ChartCornerRadius.Uniform(2f), new ChartStrokeStyle(theme.PrimaryStroke, 1.2f));
            }
        }

        var seqNum = 0;
        var msgCount = 0;
        for (var i = 0; i < model.Events.Count; i++)
        {
            var ev = model.Events[i];
            var cy = eventY[i];

            if (ev is SeqActivationEvent act)
            {
                var pi = pIndex[act.ParticipantId];
                if (act.Activate)
                {
                    PushActivation(pi, cy);
                }
                else
                {
                    PopActivation(pi, cy);
                }

                continue;
            }

            if (ev is SeqMessageEvent m)
            {
                msgCount++;
                seqNum++;
                var fi = pIndex[m.FromId];
                var ti = pIndex[m.ToId];
                var x1 = colX[fi];
                var x2 = colX[ti];
                var arrowY = cy + 18f;

                if (m.ActivateTarget)
                {
                    PushActivation(ti, arrowY);
                }

                var isDotted = m.Arrow is SeqArrowKind.DottedArrow or SeqArrowKind.DottedLine or SeqArrowKind.DottedCross or SeqArrowKind.DottedAsync;
                var lineStroke = new ChartStrokeStyle(theme.EdgeStroke, 1.5f, isDotted ? [5f, 4f] : null);
                var marker = m.Arrow switch
                {
                    SeqArrowKind.SolidArrow or SeqArrowKind.DottedArrow => MermaidMarkerKind.Arrow,
                    SeqArrowKind.SolidCross or SeqArrowKind.DottedCross => MermaidMarkerKind.Cross,
                    SeqArrowKind.SolidAsync or SeqArrowKind.DottedAsync => MermaidMarkerKind.OpenArrow,
                    _ => MermaidMarkerKind.None,
                };

                var labelText = model.AutoNumber
                    ? string.Create(CultureInfo.InvariantCulture, $"{seqNum}. {m.Label}")
                    : m.Label;

                if (fi == ti)
                {
                    // Self-message loop
                    var loopW = 42f;
                    var loopH = 22f;
                    ChartPoint[] pts =
                    [
                        new(x1, arrowY),
                        new(x1 + loopW, arrowY),
                        new(x1 + loopW, arrowY + loopH),
                        new(x1, arrowY + loopH),
                    ];
                    MermaidShapeLibrary.DrawRoundedOrthogonalPolyline(canvas, pts, new DiagramStrokeStyle(theme.EdgeStroke, 1.5f, lineStroke.DashPattern), 4f);
                    MermaidShapeLibrary.DrawMarker(canvas, marker, pts[^1], pts[^2], theme.EdgeStroke, theme.CanvasBackground);
                    canvas.DrawText(labelText, x1 + loopW + 6f, arrowY + (loopH * 0.5f), smallFont, theme.TextPrimary, ChartTextAlign.Left, ChartVerticalAlign.Middle);
                }
                else
                {
                    canvas.DrawLine(new ChartPoint(x1, arrowY), new ChartPoint(x2, arrowY), lineStroke);
                    MermaidShapeLibrary.DrawMarker(canvas, marker, new ChartPoint(x2, arrowY), new ChartPoint(x1, arrowY), theme.EdgeStroke, theme.CanvasBackground);

                    if (!string.IsNullOrWhiteSpace(labelText))
                    {
                        var midX = (x1 + x2) * 0.5f;
                        canvas.DrawText(labelText, midX, arrowY - 5f, smallFont, theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Bottom);
                    }
                }

                if (m.DeactivateSource)
                {
                    PopActivation(fi, arrowY + 4f);
                }

                continue;
            }

            if (ev is SeqNoteEvent n && msgLabels[i] is { } nl)
            {
                var i1 = pIndex[n.FirstId];
                var noteW = Math.Max(90f, nl.Width + 20f);
                var noteH = Math.Max(28f, nl.Height + 14f);
                float nx;
                if (n.Position.Contains("left", StringComparison.Ordinal))
                {
                    nx = Math.Max(12f, colX[i1] - noteW - 14f);
                }
                else if (n.Position.Contains("right", StringComparison.Ordinal))
                {
                    nx = Math.Min(totalW - noteW - 12f, colX[i1] + 14f);
                }
                else if (!string.IsNullOrEmpty(n.SecondId) && pIndex.TryGetValue(n.SecondId, out var i2))
                {
                    var minX = Math.Min(colX[i1], colX[i2]);
                    var maxX = Math.Max(colX[i1], colX[i2]);
                    noteW = Math.Max(noteW, (maxX - minX) + 56f);
                    nx = ((minX + maxX) * 0.5f) - (noteW * 0.5f);
                }
                else
                {
                    nx = colX[i1] - (noteW * 0.5f);
                }

                var noteRect = new ChartRect(nx, cy, noteW, noteH);
                MermaidShapeLibrary.DrawNodeShape(canvas, MermaidNodeShape.NoteFolded, noteRect, theme.NoteFill, new DiagramStrokeStyle(theme.NoteStroke, 1.3f));
                MermaidLabelRenderer.Draw(canvas, nl, new ChartRect(noteRect.Left + 8f, noteRect.Top + 4f, noteRect.Width - 16f, noteRect.Height - 8f), smallFont, theme.TextPrimary);
            }
        }

        // Flush any unclosed activation bars down to lifelineBottom
        foreach (var (pi, stack) in activeStarts)
        {
            while (stack.Count > 0)
            {
                PopActivation(pi, lifelineBottom - 8f);
            }
        }

        // Draw top & mirrored bottom participant boxes / actors
        void DrawParticipantRow(float topY)
        {
            for (var i = 0; i < pCount; i++)
            {
                var p = model.Participants[i];
                var rect = new ChartRect(colX[i] - (pWidths[i] * 0.5f), topY, pWidths[i], headerH);
                if (p.IsActor)
                {
                    var stickRect = new ChartRect(rect.CenterX - 18f, rect.Top, 36f, headerH - 18f);
                    MermaidShapeLibrary.DrawNodeShape(canvas, MermaidNodeShape.Actor, stickRect, theme.NodeFill, new DiagramStrokeStyle(theme.PrimaryAccent, 1.6f));
                    canvas.DrawText(p.Label, rect.CenterX, rect.Bottom - 2f, boldFont, theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Bottom);
                }
                else
                {
                    canvas.FillRoundedRect(rect, ChartCornerRadius.Uniform(theme.NodeCornerRadius + 2f), theme.NodeFill);
                    canvas.StrokeRoundedRect(rect, ChartCornerRadius.Uniform(theme.NodeCornerRadius + 2f), new ChartStrokeStyle(theme.PrimaryAccent, 1.4f));
                    if (!string.IsNullOrWhiteSpace(p.Stereotype))
                    {
                        canvas.DrawText(p.Stereotype!, rect.CenterX, rect.Top + 6f, new ChartFont("Segoe UI", 9.5f, Bold: false), theme.TextMuted, ChartTextAlign.Center, ChartVerticalAlign.Top);
                        canvas.DrawText(p.Label, rect.CenterX, rect.CenterY + 6f, boldFont, theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Middle);
                    }
                    else
                    {
                        canvas.DrawText(p.Label, rect.CenterX, rect.CenterY, boldFont, theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Middle);
                    }
                }
            }
        }

        DrawParticipantRow(headerTop);
        if (model.MirrorActors)
        {
            DrawParticipantRow(lifelineBottom);
        }

        canvas.Restore();
        return new MermaidDiagramCanvasOutput(canvas.EncodePng(), outW, outH, pCount, msgCount);
    }

    // =========================================================================
    // 2. GitGraph Renderer (Multi-lane Fluent tracks)
    // =========================================================================

    private sealed record GitCommitNode(string Id, string Branch, int StepIndex, string? Tag, string Type, int? ParentStep, int? MergeFromStep);

    private static MermaidDiagramCanvasOutput RenderGitGraph(string body, string? title, MermaidFluentTheme theme, float dpiScale)
    {
        var branches = new List<string> { "main" };
        var branchHeads = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["main"] = -1 };
        var currentBranch = "main";
        var commits = new List<GitCommitNode>();
        var autoSeq = 0;

        foreach (var raw in body.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("%%", StringComparison.Ordinal) ||
                line.StartsWith("gitGraph", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (line.StartsWith("branch ", StringComparison.OrdinalIgnoreCase))
            {
                var name = Unquote(line["branch ".Length..].Split(' ')[0].Trim());
                if (name.Length > 0 && !branchHeads.ContainsKey(name))
                {
                    branches.Add(name);
                    branchHeads[name] = branchHeads[currentBranch];
                }

                currentBranch = name;
                continue;
            }

            if (line.StartsWith("checkout ", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("switch ", StringComparison.OrdinalIgnoreCase))
            {
                var sp = line.IndexOf(' ');
                var name = Unquote(line[(sp + 1)..].Trim());
                if (!branchHeads.ContainsKey(name))
                {
                    branches.Add(name);
                    branchHeads[name] = -1;
                }

                currentBranch = name;
                continue;
            }

            if (line.StartsWith("commit", StringComparison.OrdinalIgnoreCase))
            {
                autoSeq++;
                var idMatch = GitAttrRegex("id").Match(line);
                var tagMatch = GitAttrRegex("tag").Match(line);
                var typeMatch = GitTypeRegex().Match(line);
                var cid = idMatch.Success ? idMatch.Groups[1].Value : string.Create(CultureInfo.InvariantCulture, $"c{autoSeq}");
                var tag = tagMatch.Success ? tagMatch.Groups[1].Value : null;
                var ctype = typeMatch.Success ? typeMatch.Groups[1].Value.ToUpperInvariant() : "NORMAL";
                var parent = branchHeads[currentBranch];
                var step = commits.Count;
                commits.Add(new GitCommitNode(cid, currentBranch, step, tag, ctype, parent >= 0 ? parent : null, null));
                branchHeads[currentBranch] = step;
                continue;
            }

            if (line.StartsWith("merge ", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("cherry-pick ", StringComparison.OrdinalIgnoreCase))
            {
                autoSeq++;
                var isMerge = line.StartsWith("merge ", StringComparison.OrdinalIgnoreCase);
                var rest = line[(line.IndexOf(' ') + 1)..].Trim();
                var targetName = Unquote(rest.Split(' ')[0].Trim());
                var tagMatch = GitAttrRegex("tag").Match(line);
                var idMatch = GitAttrRegex("id").Match(line);
                var cid = idMatch.Success ? idMatch.Groups[1].Value : (isMerge ? $"merge {targetName}" : $"pick {targetName}");
                var parent = branchHeads[currentBranch];
                var mergeFrom = branchHeads.TryGetValue(targetName, out var mh) && mh >= 0 ? mh : (int?)null;
                var step = commits.Count;
                commits.Add(new GitCommitNode(cid, currentBranch, step, tagMatch.Success ? tagMatch.Groups[1].Value : null, isMerge ? "MERGE" : "HIGHLIGHT", parent >= 0 ? parent : null, mergeFrom));
                branchHeads[currentBranch] = step;
            }
        }

        if (commits.Count == 0)
        {
            commits.Add(new GitCommitNode("init", "main", 0, null, "NORMAL", null, null));
        }

        var boldFont = new ChartFont("Segoe UI", 11.5f, Bold: true);
        var smallFont = new ChartFont("Segoe UI", 10.5f, Bold: false);
        var titleFont = new ChartFont("Segoe UI", theme.BaseFontSize + 2f, Bold: true);
        var leftLabelW = 118f;
        var stepW = 86f;
        var laneH = 54f;
        var topOffset = string.IsNullOrWhiteSpace(title) ? 26f : 56f;
        var totalW = Math.Max(320f, leftLabelW + (commits.Count * stepW) + 56f);
        var totalH = Math.Max(140f, topOffset + (branches.Count * laneH) + 38f);

        var (scale, outW, outH) = FitCanvasSize(totalW, totalH);
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(outW, outH, dpiScale);
        canvas.Clear(theme.CanvasBackground);
        canvas.Save();
        if (scale < 0.999f)
        {
            canvas.Scale(scale, scale);
        }

        if (!string.IsNullOrWhiteSpace(title))
        {
            canvas.DrawText(title!, totalW * 0.5f, 12f, titleFont, theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Top);
        }

        var laneIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < branches.Count; i++)
        {
            laneIndex[branches[i]] = i;
            var laneY = topOffset + (i * laneH) + 18f;
            var laneColor = theme.CategoricalPalette[i % theme.CategoricalPalette.Count];

            // Branch pill on left
            var pill = new ChartRect(14f, laneY - 12f, leftLabelW - 26f, 24f);
            canvas.FillRoundedRect(pill, ChartCornerRadius.Uniform(12f), MermaidFluentTheme.Blend(theme.NodeFill, laneColor, 0.22f));
            canvas.StrokeRoundedRect(pill, ChartCornerRadius.Uniform(12f), new ChartStrokeStyle(laneColor, 1.3f));
            canvas.DrawText(Truncate(branches[i], 14), pill.CenterX, pill.CenterY, boldFont, theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Middle);

            // Subtle guide track
            canvas.DrawLine(new ChartPoint(leftLabelW, laneY), new ChartPoint(totalW - 24f, laneY), new ChartStrokeStyle(theme.SubgraphStroke, 1f, [3f, 5f]));
        }

        ChartPoint CommitPos(int idx)
        {
            var c = commits[idx];
            return new ChartPoint(leftLabelW + 24f + (c.StepIndex * stepW), topOffset + (laneIndex[c.Branch] * laneH) + 18f);
        }

        // Draw edges first
        for (var i = 0; i < commits.Count; i++)
        {
            var c = commits[i];
            var p = CommitPos(i);
            var color = theme.CategoricalPalette[laneIndex[c.Branch] % theme.CategoricalPalette.Count];
            if (c.ParentStep is int ps)
            {
                var prev = CommitPos(ps);
                var path = new DiagramPath().MoveTo(prev.X, prev.Y);
                if (Math.Abs(prev.Y - p.Y) < 1f)
                {
                    path.LineTo(p.X, p.Y);
                }
                else
                {
                    var midX = (prev.X + p.X) * 0.5f;
                    path.CubicTo(midX, prev.Y, midX, p.Y, p.X, p.Y);
                }

                canvas.StrokePath(path, new DiagramStrokeStyle(color, 2.4f));
            }

            if (c.MergeFromStep is int ms)
            {
                var mp = CommitPos(ms);
                var mColor = theme.CategoricalPalette[laneIndex[commits[ms].Branch] % theme.CategoricalPalette.Count];
                var midX = (mp.X + p.X) * 0.5f;
                var mPath = new DiagramPath().MoveTo(mp.X, mp.Y).CubicTo(midX, mp.Y, midX, p.Y, p.X, p.Y);
                canvas.StrokePath(mPath, new DiagramStrokeStyle(mColor, 2.0f, [4f, 3f]));
            }
        }

        // Draw commit circles, tags, and IDs
        for (var i = 0; i < commits.Count; i++)
        {
            var c = commits[i];
            var p = CommitPos(i);
            var color = theme.CategoricalPalette[laneIndex[c.Branch] % theme.CategoricalPalette.Count];

            if (c.Type == "HIGHLIGHT")
            {
                var sq = new ChartRect(p.X - 8f, p.Y - 8f, 16f, 16f);
                canvas.FillRoundedRect(sq, ChartCornerRadius.Uniform(3f), color);
                canvas.StrokeRoundedRect(sq, ChartCornerRadius.Uniform(3f), new ChartStrokeStyle(theme.CanvasBackground, 2f));
            }
            else if (c.Type == "REVERSE")
            {
                canvas.DrawCircle(p, 8.5f, theme.CanvasBackground, new ChartStrokeStyle(color, 2.5f));
                canvas.DrawLine(new ChartPoint(p.X - 4f, p.Y - 4f), new ChartPoint(p.X + 4f, p.Y + 4f), new ChartStrokeStyle(color, 1.8f));
                canvas.DrawLine(new ChartPoint(p.X + 4f, p.Y - 4f), new ChartPoint(p.X - 4f, p.Y + 4f), new ChartStrokeStyle(color, 1.8f));
            }
            else
            {
                canvas.DrawCircle(p, 8f, color, new ChartStrokeStyle(theme.CanvasBackground, 2f));
            }

            canvas.DrawText(Truncate(c.Id, 12), p.X, p.Y + 14f, smallFont, theme.TextSecondary, ChartTextAlign.Center, ChartVerticalAlign.Top);

            if (!string.IsNullOrWhiteSpace(c.Tag))
            {
                var tw = Math.Max(34f, (c.Tag!.Length * 6.5f) + 12f);
                var tagRect = new ChartRect(p.X - (tw * 0.5f), p.Y - 28f, tw, 17f);
                canvas.FillRoundedRect(tagRect, ChartCornerRadius.Uniform(4f), theme.NoteFill);
                canvas.StrokeRoundedRect(tagRect, ChartCornerRadius.Uniform(4f), new ChartStrokeStyle(theme.NoteStroke, 1.1f));
                canvas.DrawText(c.Tag!, tagRect.CenterX, tagRect.CenterY, new ChartFont("Segoe UI", 9.5f, Bold: true), theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Middle);
            }
        }

        canvas.Restore();
        return new MermaidDiagramCanvasOutput(canvas.EncodePng(), outW, outH, commits.Count, Math.Max(0, commits.Count - 1));
    }

    // =========================================================================
    // 3. Block Diagram (`block-beta` / `block`)
    // =========================================================================

    private sealed record BlockCell(string Id, string Label, int Span, bool IsSpace);

    private static MermaidDiagramCanvasOutput RenderBlockDiagram(string body, string? title, MermaidFluentTheme theme, float dpiScale)
    {
        var columns = 3;
        var cells = new List<BlockCell>();
        var edges = new List<(string From, string To)>();

        foreach (var raw in body.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("%%", StringComparison.Ordinal) ||
                line.StartsWith("block", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(line, "end", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (line.StartsWith("columns ", StringComparison.OrdinalIgnoreCase))
            {
                if (int.TryParse(line["columns ".Length..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var c) && c >= 1)
                {
                    columns = Math.Clamp(c, 1, 12);
                }

                continue;
            }

            if (line.Contains("-->", StringComparison.Ordinal))
            {
                var parts = line.Split("-->", StringSplitOptions.TrimEntries);
                if (parts.Length >= 2)
                {
                    edges.Add((parts[0].Split('[')[0].Trim(), parts[1].Split('[')[0].Trim()));
                }

                continue;
            }

            foreach (var tok in SplitBlockTokens(line))
            {
                var span = 1;
                var core = tok;
                var colonIdx = core.LastIndexOf(':');
                if (colonIdx > 0 && int.TryParse(core[(colonIdx + 1)..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedSpan))
                {
                    span = Math.Clamp(parsedSpan, 1, columns);
                    core = core[..colonIdx].Trim();
                }

                if (string.Equals(core, "space", StringComparison.OrdinalIgnoreCase))
                {
                    cells.Add(new BlockCell($"__sp_{cells.Count}", string.Empty, span, IsSpace: true));
                    continue;
                }

                var br = core.IndexOfAny(['[', '(', '{']);
                var id = br > 0 ? core[..br].Trim() : core;
                var label = br > 0 ? Unquote(core[(br + 1)..].TrimEnd(']', ')', '}')) : id;
                if (id.Length > 0)
                {
                    cells.Add(new BlockCell(id, label, span, IsSpace: false));
                }
            }
        }

        if (cells.Count == 0)
        {
            throw new MermaidParseException(1, "No blocks found in block diagram.");
        }

        // Pack cells onto rows of `columns`
        var placed = new List<(BlockCell Cell, int Row, int Col)>();
        var curRow = 0;
        var curCol = 0;
        foreach (var cell in cells)
        {
            var sp = Math.Min(cell.Span, columns);
            if (curCol + sp > columns)
            {
                curRow++;
                curCol = 0;
            }

            placed.Add((cell, curRow, curCol));
            curCol += sp;
            if (curCol >= columns)
            {
                curRow++;
                curCol = 0;
            }
        }

        var rowCount = Math.Max(1, placed.Max(static p => p.Row) + 1);
        var cellW = 148f;
        var cellH = 54f;
        var gap = 14f;
        var pad = 24f;
        var titleH = string.IsNullOrWhiteSpace(title) ? 0f : 32f;
        var totalW = (pad * 2f) + (columns * cellW) + ((columns - 1) * gap);
        var totalH = (pad * 2f) + titleH + (rowCount * cellH) + ((rowCount - 1) * gap);

        var (scale, outW, outH) = FitCanvasSize(totalW, totalH);
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(outW, outH, dpiScale);
        canvas.Clear(theme.CanvasBackground);
        canvas.Save();
        if (scale < 0.999f)
        {
            canvas.Scale(scale, scale);
        }

        var baseFont = new ChartFont("Segoe UI", theme.BaseFontSize, Bold: false);
        var titleFont = new ChartFont("Segoe UI", theme.BaseFontSize + 2f, Bold: true);
        if (!string.IsNullOrWhiteSpace(title))
        {
            canvas.DrawText(title!, totalW * 0.5f, 12f, titleFont, theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Top);
        }

        var rects = new Dictionary<string, ChartRect>(StringComparer.Ordinal);
        var colorIdx = 0;
        foreach (var (cell, row, col) in placed)
        {
            if (cell.IsSpace)
            {
                continue;
            }

            var x = pad + (col * (cellW + gap));
            var y = pad + titleH + (row * (cellH + gap));
            var w = (cell.Span * cellW) + ((cell.Span - 1) * gap);
            var r = new ChartRect(x, y, w, cellH);
            rects[cell.Id] = r;
            var accent = theme.CategoricalPalette[colorIdx++ % theme.CategoricalPalette.Count];
            canvas.FillRoundedRect(r, ChartCornerRadius.Uniform(theme.NodeCornerRadius + 2f), MermaidFluentTheme.Blend(theme.NodeFill, accent, 0.14f));
            canvas.StrokeRoundedRect(r, ChartCornerRadius.Uniform(theme.NodeCornerRadius + 2f), new ChartStrokeStyle(accent, 1.4f));
            canvas.DrawText(cell.Label, r.CenterX, r.CenterY, baseFont, theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Middle);
        }

        foreach (var (from, to) in edges)
        {
            if (rects.TryGetValue(from, out var r1) && rects.TryGetValue(to, out var r2))
            {
                var p1 = new ChartPoint(r1.CenterX, r1.CenterY);
                var p2 = new ChartPoint(r2.CenterX, r2.CenterY);
                canvas.DrawLine(p1, p2, new ChartStrokeStyle(theme.EdgeStroke, 1.5f));
                MermaidShapeLibrary.DrawMarker(canvas, MermaidMarkerKind.Arrow, p2, p1, theme.EdgeStroke, theme.CanvasBackground);
            }
        }

        canvas.Restore();
        return new MermaidDiagramCanvasOutput(canvas.EncodePng(), outW, outH, rects.Count, edges.Count);
    }

    // =========================================================================
    // 4. Packet Diagram (`packet-beta` / `packet`)
    // =========================================================================

    private sealed record PacketField(int StartBit, int EndBit, string Label);

    private static MermaidDiagramCanvasOutput RenderPacketDiagram(string body, string? title, MermaidFluentTheme theme, float dpiScale)
    {
        var fields = new List<PacketField>();
        var cursorBit = 0;
        var parsedTitle = title;

        foreach (var raw in body.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("%%", StringComparison.Ordinal) ||
                line.StartsWith("packet", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (line.StartsWith("title ", StringComparison.OrdinalIgnoreCase))
            {
                parsedTitle = line["title ".Length..].Trim();
                continue;
            }

            var colon = line.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            var rangePart = line[..colon].Trim();
            var label = Unquote(line[(colon + 1)..].Trim());
            if (rangePart.StartsWith('+'))
            {
                if (int.TryParse(rangePart[1..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var widthBits) && widthBits > 0)
                {
                    fields.Add(new PacketField(cursorBit, cursorBit + widthBits - 1, label));
                    cursorBit += widthBits;
                }
            }
            else if (rangePart.Contains('-', StringComparison.Ordinal))
            {
                var bits = rangePart.Split('-', 2);
                if (int.TryParse(bits[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) &&
                    int.TryParse(bits[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var e) && e >= s)
                {
                    fields.Add(new PacketField(s, e, label));
                    cursorBit = Math.Max(cursorBit, e + 1);
                }
            }
            else if (int.TryParse(rangePart, NumberStyles.Integer, CultureInfo.InvariantCulture, out var singleBit))
            {
                fields.Add(new PacketField(singleBit, singleBit, label));
                cursorBit = Math.Max(cursorBit, singleBit + 1);
            }
        }

        if (fields.Count == 0)
        {
            throw new MermaidParseException(1, "No bit fields found in packet diagram.");
        }

        const int bitsPerRow = 32;
        var maxBit = fields.Max(static f => f.EndBit);
        var totalRows = (maxBit / bitsPerRow) + 1;
        var bitW = 24f;
        var rowH = 44f;
        var rowGap = 20f;
        var pad = 24f;
        var titleH = string.IsNullOrWhiteSpace(parsedTitle) ? 0f : 32f;
        var rulerH = 22f;
        var totalW = (pad * 2f) + (bitsPerRow * bitW);
        var totalH = (pad * 2f) + titleH + rulerH + (totalRows * (rowH + rowGap));

        var (scale, outW, outH) = FitCanvasSize(totalW, totalH);
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(outW, outH, dpiScale);
        canvas.Clear(theme.CanvasBackground);
        canvas.Save();
        if (scale < 0.999f)
        {
            canvas.Scale(scale, scale);
        }

        var smallFont = new ChartFont("Segoe UI", 10f, Bold: false);
        var cellFont = new ChartFont("Segoe UI", 11.5f, Bold: false);
        var titleFont = new ChartFont("Segoe UI", theme.BaseFontSize + 2f, Bold: true);
        if (!string.IsNullOrWhiteSpace(parsedTitle))
        {
            canvas.DrawText(parsedTitle!, totalW * 0.5f, 12f, titleFont, theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Top);
        }

        // 0..31 bit ruler header
        var rulerY = pad + titleH;
        for (var b = 0; b < bitsPerRow; b++)
        {
            if (b % 4 == 0 || b == bitsPerRow - 1)
            {
                canvas.DrawText(b.ToString(CultureInfo.InvariantCulture), pad + ((b + 0.5f) * bitW), rulerY, smallFont, theme.TextMuted, ChartTextAlign.Center, ChartVerticalAlign.Top);
            }
        }

        // Render each field (splitting cleanly across 32-bit row boundaries)
        for (var idx = 0; idx < fields.Count; idx++)
        {
            var f = fields[idx];
            var accent = theme.CategoricalPalette[idx % theme.CategoricalPalette.Count];
            var cur = f.StartBit;
            while (cur <= f.EndBit)
            {
                var row = cur / bitsPerRow;
                var colStart = cur % bitsPerRow;
                var rowEndBit = Math.Min(f.EndBit, ((row + 1) * bitsPerRow) - 1);
                var span = rowEndBit - cur + 1;
                var rx = pad + (colStart * bitW);
                var ry = rulerY + rulerH + (row * (rowH + rowGap));
                var rw = span * bitW;
                var rect = new ChartRect(rx, ry, rw, rowH);

                canvas.FillRoundedRect(rect, ChartCornerRadius.Uniform(3f), MermaidFluentTheme.Blend(theme.NodeFill, accent, 0.14f));
                canvas.StrokeRoundedRect(rect, ChartCornerRadius.Uniform(3f), new ChartStrokeStyle(accent, 1.3f));

                var rangeText = cur == rowEndBit
                    ? cur.ToString(CultureInfo.InvariantCulture)
                    : string.Create(CultureInfo.InvariantCulture, $"{cur}-{rowEndBit}");
                canvas.DrawText(rangeText, rect.Left + 4f, rect.Top + 2f, new ChartFont("Segoe UI", 8.5f, Bold: false), theme.TextMuted, ChartTextAlign.Left, ChartVerticalAlign.Top);
                canvas.DrawText(Truncate(f.Label, Math.Max(4, span * 3)), rect.CenterX, rect.CenterY + 4f, cellFont, theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Middle);

                cur = rowEndBit + 1;
            }
        }

        canvas.Restore();
        return new MermaidDiagramCanvasOutput(canvas.EncodePng(), outW, outH, fields.Count, 0);
    }

    // =========================================================================
    // 5. Kanban Board Renderer
    // =========================================================================

    private sealed record KanbanCard(string Title, string? Assigned, string? Ticket, string? Priority);

    private sealed record KanbanColumn(string Title, List<KanbanCard> Cards);

    private static MermaidDiagramCanvasOutput RenderKanbanDiagram(string body, string? title, MermaidFluentTheme theme, float dpiScale)
    {
        var columns = new List<KanbanColumn>();
        var baseIndent = -1;

        foreach (var raw in body.Split('\n'))
        {
            var trimmed = raw.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("%%", StringComparison.Ordinal) ||
                trimmed.StartsWith("kanban", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var indent = raw.Length - raw.TrimStart(' ', '\t').Length;
            if (baseIndent < 0)
            {
                baseIndent = indent;
            }

            var isColumn = indent <= baseIndent;
            if (isColumn)
            {
                var label = ExtractKanbanLabel(trimmed, out _, out _, out _);
                columns.Add(new KanbanColumn(label, []));
            }
            else
            {
                if (columns.Count == 0)
                {
                    columns.Add(new KanbanColumn("Tasks", []));
                }

                var label = ExtractKanbanLabel(trimmed, out var assigned, out var ticket, out var priority);
                columns[^1].Cards.Add(new KanbanCard(label, assigned, ticket, priority));
            }
        }

        if (columns.Count == 0)
        {
            throw new MermaidParseException(1, "No columns found in kanban diagram.");
        }

        var colW = 200f;
        var colGap = 16f;
        var cardH = 62f;
        var cardGap = 10f;
        var colHeaderH = 36f;
        var pad = 20f;
        var titleH = string.IsNullOrWhiteSpace(title) ? 0f : 32f;
        var maxCards = Math.Max(1, columns.Max(static c => c.Cards.Count));
        var colH = colHeaderH + (maxCards * (cardH + cardGap)) + 16f;
        var totalW = (pad * 2f) + (columns.Count * colW) + ((columns.Count - 1) * colGap);
        var totalH = (pad * 2f) + titleH + colH;

        var (scale, outW, outH) = FitCanvasSize(totalW, totalH);
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(outW, outH, dpiScale);
        canvas.Clear(theme.CanvasBackground);
        canvas.Save();
        if (scale < 0.999f)
        {
            canvas.Scale(scale, scale);
        }

        var boldFont = new ChartFont("Segoe UI", 12.5f, Bold: true);
        var cardFont = new ChartFont("Segoe UI", 11.5f, Bold: false);
        var metaFont = new ChartFont("Segoe UI", 9.5f, Bold: false);
        var titleFont = new ChartFont("Segoe UI", theme.BaseFontSize + 2f, Bold: true);
        if (!string.IsNullOrWhiteSpace(title))
        {
            canvas.DrawText(title!, totalW * 0.5f, 10f, titleFont, theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Top);
        }

        var cardCount = 0;
        for (var ci = 0; ci < columns.Count; ci++)
        {
            var col = columns[ci];
            var accent = theme.CategoricalPalette[ci % theme.CategoricalPalette.Count];
            var cx = pad + (ci * (colW + colGap));
            var cy = pad + titleH;
            var colRect = new ChartRect(cx, cy, colW, colH);
            canvas.FillRoundedRect(colRect, ChartCornerRadius.Uniform(theme.GroupCornerRadius), theme.SubgraphFill);
            canvas.StrokeRoundedRect(colRect, ChartCornerRadius.Uniform(theme.GroupCornerRadius), new ChartStrokeStyle(theme.SubgraphStroke, 1.1f));

            // Top accent bar
            canvas.FillRoundedRect(new ChartRect(cx, cy, colW, 4f), ChartCornerRadius.Uniform(2f), accent);
            canvas.DrawText(col.Title, cx + 12f, cy + 12f, boldFont, theme.TextPrimary, ChartTextAlign.Left, ChartVerticalAlign.Top);

            for (var ki = 0; ki < col.Cards.Count; ki++)
            {
                cardCount++;
                var card = col.Cards[ki];
                var ky = cy + colHeaderH + 4f + (ki * (cardH + cardGap));
                var cardRect = new ChartRect(cx + 10f, ky, colW - 20f, cardH);
                canvas.FillRoundedRect(cardRect, ChartCornerRadius.Uniform(6f), theme.NodeFill);
                canvas.StrokeRoundedRect(cardRect, ChartCornerRadius.Uniform(6f), new ChartStrokeStyle(theme.NodeStroke, 1.1f));

                if (!string.IsNullOrWhiteSpace(card.Priority))
                {
                    var pColor = card.Priority!.Contains("High", StringComparison.OrdinalIgnoreCase)
                        ? theme.ErrorStroke
                        : card.Priority.Contains("Low", StringComparison.OrdinalIgnoreCase)
                            ? theme.CategoricalPalette[1]
                            : theme.NoteStroke;
                    canvas.FillRoundedRect(new ChartRect(cardRect.Left, cardRect.Top + 6f, 3.5f, cardRect.Height - 12f), ChartCornerRadius.Uniform(2f), pColor);
                }

                canvas.DrawText(Truncate(card.Title, 24), cardRect.Left + 10f, cardRect.Top + 10f, cardFont, theme.TextPrimary, ChartTextAlign.Left, ChartVerticalAlign.Top);
                var metaParts = new List<string>();
                if (!string.IsNullOrWhiteSpace(card.Ticket))
                {
                    metaParts.Add(card.Ticket!);
                }

                if (!string.IsNullOrWhiteSpace(card.Assigned))
                {
                    metaParts.Add($"@{card.Assigned}");
                }

                if (metaParts.Count > 0)
                {
                    canvas.DrawText(Truncate(string.Join("  ", metaParts), 28), cardRect.Left + 10f, cardRect.Bottom - 10f, metaFont, theme.TextMuted, ChartTextAlign.Left, ChartVerticalAlign.Bottom);
                }
            }
        }

        canvas.Restore();
        return new MermaidDiagramCanvasOutput(canvas.EncodePng(), outW, outH, columns.Count + cardCount, 0);
    }

    // =========================================================================
    // 6. C4 Architecture Diagrams (Context/Container/Component/Dynamic/Deployment)
    // =========================================================================

    private static MermaidDiagramCanvasOutput RenderC4Diagram(string body, string? title, MermaidFluentTheme theme, float dpiScale)
    {
        // Lower C4 elements & boundaries onto the Sugiyama hierarchical engine for clean auto-layout!
        var nodes = new List<HierarchicalNode>();
        var edges = new List<HierarchicalEdge>();
        var subgraphs = new List<HierarchicalSubgraph>();
        var boundaryStack = new Stack<string>();
        var classDefs = new Dictionary<string, MermaidNodeStyle>(StringComparer.Ordinal)
        {
            ["person"] = new(Fill: MermaidFluentTheme.Blend(theme.NodeFill, theme.PrimaryAccent, 0.25f), Stroke: theme.PrimaryAccent),
            ["external"] = new(Fill: theme.SurfaceFill, Stroke: theme.TextMuted),
            ["internal"] = new(Fill: theme.PrimaryFill, Stroke: theme.PrimaryStroke),
        };
        var parsedTitle = title;

        foreach (var raw in body.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("%%", StringComparison.Ordinal) ||
                line.StartsWith("C4", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (line.StartsWith("title ", StringComparison.OrdinalIgnoreCase))
            {
                parsedTitle = line["title ".Length..].Trim();
                continue;
            }

            if (line == "}")
            {
                if (boundaryStack.Count > 0)
                {
                    boundaryStack.Pop();
                }

                continue;
            }

            var callMatch = C4CallRegex().Match(line);
            if (!callMatch.Success)
            {
                continue;
            }

            var fn = callMatch.Groups[1].Value;
            var args = SplitCsvArgs(callMatch.Groups[2].Value);
            var isBoundary = fn.Contains("Boundary", StringComparison.OrdinalIgnoreCase) ||
                             fn.StartsWith("Deployment_Node", StringComparison.OrdinalIgnoreCase) ||
                             fn.StartsWith("Node", StringComparison.OrdinalIgnoreCase);

            if (isBoundary && args.Count >= 2)
            {
                var bid = args[0];
                var bTitle = args[1];
                var parent = boundaryStack.Count > 0 ? boundaryStack.Peek() : null;
                subgraphs.Add(new HierarchicalSubgraph(bid, bTitle, parent));
                if (line.EndsWith('{'))
                {
                    boundaryStack.Push(bid);
                }

                continue;
            }

            if (fn.StartsWith("Rel", StringComparison.OrdinalIgnoreCase) ||
                fn.StartsWith("BiRel", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Count >= 3)
                {
                    var relLabel = args.Count >= 4 && !string.IsNullOrWhiteSpace(args[3])
                        ? $"{args[2]}\n[{args[3]}]"
                        : args[2];
                    var bi = fn.StartsWith("BiRel", StringComparison.OrdinalIgnoreCase);
                    edges.Add(new HierarchicalEdge(
                        args[0],
                        args[1],
                        relLabel,
                        EdgeLineStyle.Solid,
                        bi ? MermaidMarkerKind.Arrow : MermaidMarkerKind.None,
                        MermaidMarkerKind.Arrow));
                }

                continue;
            }

            if (args.Count >= 2)
            {
                var id = args[0];
                var label = args[1];
                var desc = args.Count >= 3 ? args[2] : null;
                var tech = args.Count >= 4 ? args[3] : null;
                var fullLabel = string.IsNullOrWhiteSpace(desc) ? label : $"{label}\n{desc}";
                var isDb = fn.Contains("Db", StringComparison.OrdinalIgnoreCase);
                var isPerson = fn.StartsWith("Person", StringComparison.OrdinalIgnoreCase);
                var isExt = fn.Contains("_Ext", StringComparison.OrdinalIgnoreCase);
                var shape = isDb ? MermaidNodeShape.Cylinder : isPerson ? MermaidNodeShape.Stadium : MermaidNodeShape.Rounded;
                var stereo = !string.IsNullOrWhiteSpace(tech) ? $"<<{fn}: {tech}>>" : $"<<{fn}>>";
                var cls = isExt ? "external" : isPerson ? "person" : "internal";
                nodes.Add(new HierarchicalNode(
                    id,
                    fullLabel,
                    shape,
                    SubgraphId: boundaryStack.Count > 0 ? boundaryStack.Peek() : null,
                    ClassName: cls,
                    Stereotype: stereo));
            }
        }

        if (nodes.Count == 0)
        {
            throw new MermaidParseException(1, "No C4 elements found.");
        }

        var model = new HierarchicalDiagramModel("c4", GraphDirection.TopBottom, nodes, edges, subgraphs, classDefs, parsedTitle, UseOrthogonalRouting: true);
        return HierarchicalFamilyRenderer.Render(model, theme, SanitizedMermaidConfig.Empty, dpiScale);
    }

    // =========================================================================
    // 7. Event Modeling Renderer (Swimlanes + Colored Sticky Cards)
    // =========================================================================

    private sealed record EventModelItem(string Lane, string Kind, string Label);

    private static MermaidDiagramCanvasOutput RenderEventModeling(string body, string? title, MermaidFluentTheme theme, float dpiScale)
    {
        var items = new List<EventModelItem>();
        var currentLane = "System";

        foreach (var raw in body.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("%%", StringComparison.Ordinal) ||
                line.StartsWith("eventmodeling", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (line.StartsWith("swimlane ", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("lane ", StringComparison.OrdinalIgnoreCase))
            {
                currentLane = line[(line.IndexOf(' ') + 1)..].Trim().TrimEnd(':');
                continue;
            }

            var colon = line.IndexOf(':');
            if (colon > 0)
            {
                var kind = line[..colon].Trim().ToLowerInvariant();
                var lbl = line[(colon + 1)..].Trim();
                items.Add(new EventModelItem(currentLane, kind, lbl));
            }
            else if (line.Contains("->", StringComparison.Ordinal))
            {
                var parts = line.Split("->", StringSplitOptions.TrimEntries);
                foreach (var p in parts)
                {
                    if (p.Length > 0)
                    {
                        items.Add(new EventModelItem(currentLane, "event", p));
                    }
                }
            }
            else
            {
                items.Add(new EventModelItem(currentLane, "event", line));
            }
        }

        if (items.Count == 0)
        {
            throw new MermaidParseException(1, "No events or commands found in eventmodeling diagram.");
        }

        var lanes = items.Select(static i => i.Lane).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var cardW = 132f;
        var cardH = 56f;
        var gapX = 24f;
        var laneH = 84f;
        var leftW = 120f;
        var titleH = string.IsNullOrWhiteSpace(title) ? 0f : 32f;
        var totalW = Math.Max(340f, leftW + (items.Count * (cardW + gapX)) + 36f);
        var totalH = Math.Max(160f, titleH + (lanes.Count * laneH) + 36f);

        var (scale, outW, outH) = FitCanvasSize(totalW, totalH);
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(outW, outH, dpiScale);
        canvas.Clear(theme.CanvasBackground);
        canvas.Save();
        if (scale < 0.999f)
        {
            canvas.Scale(scale, scale);
        }

        var boldFont = new ChartFont("Segoe UI", 11.5f, Bold: true);
        var smallFont = new ChartFont("Segoe UI", 10.5f, Bold: false);
        if (!string.IsNullOrWhiteSpace(title))
        {
            canvas.DrawText(title!, totalW * 0.5f, 12f, new ChartFont("Segoe UI", theme.BaseFontSize + 2f, Bold: true), theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Top);
        }

        for (var li = 0; li < lanes.Count; li++)
        {
            var ly = 16f + titleH + (li * laneH);
            canvas.FillRoundedRect(new ChartRect(14f, ly, totalW - 28f, laneH - 8f), ChartCornerRadius.Uniform(6f), theme.SubgraphFill);
            canvas.StrokeRoundedRect(new ChartRect(14f, ly, totalW - 28f, laneH - 8f), ChartCornerRadius.Uniform(6f), new ChartStrokeStyle(theme.SubgraphStroke, 1f));
            canvas.DrawText(Truncate(lanes[li], 14), 24f, ly + ((laneH - 8f) * 0.5f), boldFont, theme.TextSecondary, ChartTextAlign.Left, ChartVerticalAlign.Middle);
        }

        ChartPoint? prevCenter = null;
        for (var idx = 0; idx < items.Count; idx++)
        {
            var item = items[idx];
            var li = lanes.FindIndex(l => string.Equals(l, item.Lane, StringComparison.OrdinalIgnoreCase));
            var x = leftW + (idx * (cardW + gapX));
            var y = 16f + titleH + (li * laneH) + ((laneH - 8f - cardH) * 0.5f);
            var rect = new ChartRect(x, y, cardW, cardH);

            var color = item.Kind switch
            {
                "command" or "cmd" => theme.CategoricalPalette[0],
                "view" or "readmodel" or "projection" => theme.CategoricalPalette[1],
                "event" or "evt" => theme.CategoricalPalette[2],
                _ => theme.CategoricalPalette[3],
            };

            if (prevCenter is { } pc)
            {
                var curLeft = new ChartPoint(rect.Left, rect.CenterY);
                canvas.DrawLine(pc, curLeft, new ChartStrokeStyle(theme.EdgeStroke, 1.3f));
                MermaidShapeLibrary.DrawMarker(canvas, MermaidMarkerKind.Arrow, curLeft, pc, theme.EdgeStroke, theme.CanvasBackground);
            }

            canvas.FillRoundedRect(rect, ChartCornerRadius.Uniform(6f), MermaidFluentTheme.Blend(theme.NodeFill, color, 0.22f));
            canvas.StrokeRoundedRect(rect, ChartCornerRadius.Uniform(6f), new ChartStrokeStyle(color, 1.4f));
            canvas.DrawText(item.Kind.ToUpperInvariant(), rect.Left + 8f, rect.Top + 6f, new ChartFont("Segoe UI", 8.5f, Bold: true), color, ChartTextAlign.Left, ChartVerticalAlign.Top);
            canvas.DrawText(Truncate(item.Label, 18), rect.CenterX, rect.CenterY + 6f, smallFont, theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Middle);
            prevCenter = new ChartPoint(rect.Right, rect.CenterY);
        }

        canvas.Restore();
        return new MermaidDiagramCanvasOutput(canvas.EncodePng(), outW, outH, items.Count, Math.Max(0, items.Count - 1));
    }

    // =========================================================================
    // 8. Railroad Syntax Diagram Renderer
    // =========================================================================

    private sealed record RailroadToken(string Text, bool IsTerminal, bool IsOptional, bool IsRepeat);

    private static MermaidDiagramCanvasOutput RenderRailroadDiagram(string body, string? title, MermaidFluentTheme theme, float dpiScale)
    {
        var tracks = new List<List<RailroadToken>>();
        foreach (var raw in body.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("%%", StringComparison.Ordinal) ||
                line.StartsWith("railroad", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // Support simple EBNF / Mermaid railroad lines split by '|' for alternatives
            foreach (var branch in line.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var row = new List<RailroadToken>();
                foreach (Match m in RailroadTokenRegex().Matches(branch))
                {
                    var rawTok = m.Value;
                    var isOpt = rawTok.EndsWith('?');
                    var isRep = rawTok.EndsWith('*') || rawTok.EndsWith('+');
                    var clean = rawTok.TrimEnd('?', '*', '+');
                    var isTerm = (clean.StartsWith('"') && clean.EndsWith('"')) || (clean.StartsWith('\'') && clean.EndsWith('\''));
                    var text = Unquote(clean);
                    if (text.Length > 0)
                    {
                        row.Add(new RailroadToken(text, isTerm, isOpt, isRep));
                    }
                }

                if (row.Count > 0)
                {
                    tracks.Add(row);
                }
            }
        }

        if (tracks.Count == 0)
        {
            throw new MermaidParseException(1, "No syntax tokens found in railroad diagram.");
        }

        var font = new ChartFont("Segoe UI", 12f, Bold: false);
        var monoFont = new ChartFont("Cascadia Mono", 11.5f, Bold: true);
        var titleH = string.IsNullOrWhiteSpace(title) ? 0f : 32f;
        var rowH = 58f;
        var trackWidths = tracks.Select(t => t.Sum(tok => Math.Max(56f, (tok.Text.Length * 8.2f) + 26f) + 24f)).ToList();
        var totalW = Math.Max(280f, trackWidths.Max() + 104f);
        var totalH = Math.Max(110f, titleH + (tracks.Count * rowH) + 34f);

        var (scale, outW, outH) = FitCanvasSize(totalW, totalH);
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(outW, outH, dpiScale);
        canvas.Clear(theme.CanvasBackground);
        canvas.Save();
        if (scale < 0.999f)
        {
            canvas.Scale(scale, scale);
        }

        if (!string.IsNullOrWhiteSpace(title))
        {
            canvas.DrawText(title!, totalW * 0.5f, 12f, new ChartFont("Segoe UI", theme.BaseFontSize + 2f, Bold: true), theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Top);
        }

        var railStroke = new ChartStrokeStyle(theme.EdgeStroke, 1.8f);
        var startX = 24f;
        var endX = totalW - 24f;
        var mainY = 24f + titleH + (rowH * 0.5f);

        // Start & end railroad circles
        canvas.DrawCircle(new ChartPoint(startX, mainY), 5f, theme.PrimaryAccent);
        canvas.DrawCircle(new ChartPoint(endX, mainY), 5f, theme.PrimaryAccent);
        canvas.DrawCircle(new ChartPoint(endX - 9f, mainY), 2.5f, theme.PrimaryAccent);

        var nodeCount = 0;
        for (var ri = 0; ri < tracks.Count; ri++)
        {
            var row = tracks[ri];
            var ry = 24f + titleH + (ri * rowH) + (rowH * 0.5f);
            var curX = startX + 26f;

            // Connect branch to main entry/exit rails
            if (ri == 0)
            {
                canvas.DrawLine(new ChartPoint(startX + 5f, ry), new ChartPoint(curX, ry), railStroke);
            }
            else
            {
                var pIn = new DiagramPath()
                    .MoveTo(startX + 12f, mainY)
                    .LineTo(startX + 12f, ry - 8f)
                    .QuadTo(startX + 12f, ry, startX + 22f, ry)
                    .LineTo(curX, ry);
                canvas.StrokePath(pIn, new DiagramStrokeStyle(theme.EdgeStroke, 1.8f));
            }

            foreach (var tok in row)
            {
                nodeCount++;
                var tw = Math.Max(56f, (tok.Text.Length * 8.2f) + 26f);
                var th = 28f;
                var box = new ChartRect(curX, ry - (th * 0.5f), tw, th);

                if (tok.IsOptional)
                {
                    var bypass = new DiagramPath()
                        .MoveTo(curX - 10f, ry)
                        .QuadTo(curX - 10f, ry - 20f, curX + 4f, ry - 20f)
                        .LineTo(curX + tw - 4f, ry - 20f)
                        .QuadTo(curX + tw + 10f, ry - 20f, curX + tw + 10f, ry);
                    canvas.StrokePath(bypass, new DiagramStrokeStyle(theme.EdgeStroke, 1.3f, [3f, 3f]));
                }

                if (tok.IsRepeat)
                {
                    var loop = new DiagramPath()
                        .MoveTo(curX + tw + 6f, ry)
                        .QuadTo(curX + tw + 6f, ry + 20f, curX + tw - 6f, ry + 20f)
                        .LineTo(curX + 6f, ry + 20f)
                        .QuadTo(curX - 6f, ry + 20f, curX - 6f, ry);
                    canvas.StrokePath(loop, new DiagramStrokeStyle(theme.PrimaryAccent, 1.4f));
                }

                if (tok.IsTerminal)
                {
                    canvas.FillRoundedRect(box, ChartCornerRadius.Uniform(th * 0.5f), theme.PrimaryFill);
                    canvas.StrokeRoundedRect(box, ChartCornerRadius.Uniform(th * 0.5f), new ChartStrokeStyle(theme.PrimaryStroke, 1.5f));
                    canvas.DrawText(tok.Text, box.CenterX, box.CenterY, monoFont, theme.PrimaryText, ChartTextAlign.Center, ChartVerticalAlign.Middle);
                }
                else
                {
                    canvas.FillRoundedRect(box, ChartCornerRadius.Uniform(4f), theme.NodeFill);
                    canvas.StrokeRoundedRect(box, ChartCornerRadius.Uniform(4f), new ChartStrokeStyle(theme.NodeStroke, 1.4f));
                    canvas.DrawText(tok.Text, box.CenterX, box.CenterY, font, theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Middle);
                }

                canvas.DrawLine(new ChartPoint(box.Right, ry), new ChartPoint(box.Right + 24f, ry), railStroke);
                curX = box.Right + 24f;
            }

            if (ri == 0)
            {
                canvas.DrawLine(new ChartPoint(curX, ry), new ChartPoint(endX - 5f, ry), railStroke);
            }
            else
            {
                var pOut = new DiagramPath()
                    .MoveTo(curX, ry)
                    .LineTo(endX - 22f, ry)
                    .QuadTo(endX - 14f, ry, endX - 14f, ry - 8f)
                    .LineTo(endX - 14f, mainY);
                canvas.StrokePath(pOut, new DiagramStrokeStyle(theme.EdgeStroke, 1.8f));
            }
        }

        canvas.Restore();
        return new MermaidDiagramCanvasOutput(canvas.EncodePng(), outW, outH, nodeCount, tracks.Count);
    }

    // =========================================================================
    // Shared Helpers
    // =========================================================================

    internal static (float Scale, int OutWidth, int OutHeight) FitCanvasSize(float rawW, float rawH)
    {
        var scale = 1.0f;
        if (rawW > 1600f)
        {
            scale = Math.Min(scale, 1600f / rawW);
        }

        if (rawH > 1400f)
        {
            scale = Math.Min(scale, 1400f / rawH);
        }

        return (scale, Math.Max(160, (int)Math.Ceiling(rawW * scale)), Math.Max(100, (int)Math.Ceiling(rawH * scale)));
    }

    private static string Unquote(string s)
    {
        var t = s.Trim();
        if (t.Length >= 2 && ((t[0] == '"' && t[^1] == '"') || (t[0] == '\'' && t[^1] == '\'')))
        {
            return t[1..^1];
        }

        return t;
    }

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : $"{s[..Math.Max(1, max - 1)]}...";

    private static List<string> SplitBlockTokens(string line)
    {
        var result = new List<string>();
        var sb = new StringBuilder();
        var depth = 0;
        var inQuote = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"')
            {
                inQuote = !inQuote;
            }
            else if (!inQuote)
            {
                if (c is '[' or '(' or '{')
                {
                    depth++;
                }
                else if (c is ']' or ')' or '}')
                {
                    depth = Math.Max(0, depth - 1);
                }
                else if (char.IsWhiteSpace(c) && depth == 0)
                {
                    if (sb.Length > 0)
                    {
                        result.Add(sb.ToString());
                        sb.Clear();
                    }

                    continue;
                }
            }

            sb.Append(c);
        }

        if (sb.Length > 0)
        {
            result.Add(sb.ToString());
        }

        return result;
    }

    private static string ExtractKanbanLabel(string line, out string? assigned, out string? ticket, out string? priority)
    {
        assigned = null;
        ticket = null;
        priority = null;
        var working = line;
        var metaIdx = working.IndexOf("@{", StringComparison.Ordinal);
        if (metaIdx >= 0 && working.EndsWith('}'))
        {
            var meta = working[(metaIdx + 2)..^1];
            working = working[..metaIdx].Trim();
            foreach (var kv in meta.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var c = kv.IndexOf(':');
                if (c <= 0)
                {
                    continue;
                }

                var k = kv[..c].Trim();
                var v = Unquote(kv[(c + 1)..].Trim());
                if (string.Equals(k, "assigned", StringComparison.OrdinalIgnoreCase))
                {
                    assigned = v;
                }
                else if (string.Equals(k, "ticket", StringComparison.OrdinalIgnoreCase))
                {
                    ticket = v;
                }
                else if (string.Equals(k, "priority", StringComparison.OrdinalIgnoreCase))
                {
                    priority = v;
                }
            }
        }

        var br = working.IndexOf('[');
        if (br >= 0 && working.EndsWith(']'))
        {
            return Unquote(working[(br + 1)..^1]);
        }

        return Unquote(working);
    }

    private static List<string> SplitCsvArgs(string raw)
    {
        var result = new List<string>();
        var sb = new StringBuilder();
        var inQuote = false;
        for (var i = 0; i < raw.Length; i++)
        {
            var c = raw[i];
            if (c == '"')
            {
                inQuote = !inQuote;
                continue;
            }

            if (c == ',' && !inQuote)
            {
                result.Add(sb.ToString().Trim());
                sb.Clear();
                continue;
            }

            sb.Append(c);
        }

        if (sb.Length > 0)
        {
            result.Add(sb.ToString().Trim());
        }

        return result;
    }

    private static Regex GitAttrRegex(string attr) =>
        new($@"\b{attr}\s*:\s*""([^""]+)""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    [GeneratedRegex(@"^(participant|actor)\s+([^\s]+)(?:\s+as\s+(.+))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SeqParticipantRegex();

    [GeneratedRegex(@"^Note\s+(left of|right of|over)\s+([^,:]+)(?:\s*,\s*([^:]+))?\s*:\s*(.+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SeqNoteRegex();

    [GeneratedRegex(@"^(loop|alt|opt|par|critical|break|rect)\b(.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SeqBlockStartRegex();

    [GeneratedRegex(@"^(else|and|option)\b(.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SeqBlockDividerRegex();

    [GeneratedRegex(@"^([^-\r\n]+?)\s*(-->>|->>|-->|->|--x|-x|--\)|-\))([+-]?)\s*([^:\r\n]+?)(?:\s*:\s*(.*))?$", RegexOptions.CultureInvariant)]
    private static partial Regex SeqMessageRegex();

    [GeneratedRegex(@"^@([A-Za-z]+)\s+(.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex ZenStereotypeRegex();

    [GeneratedRegex(@"^(if|while|for|forEach|try|par|opt)\b(.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ZenControlRegex();

    [GeneratedRegex(@"^(?:([A-Za-z_][A-Za-z0-9_]*)\s*->\s*)?([A-Za-z_][A-Za-z0-9_]*)\.([A-Za-z_][A-Za-z0-9_]*\s*\([^)]*\))$", RegexOptions.CultureInvariant)]
    private static partial Regex ZenCallRegex();

    [GeneratedRegex(@"^([A-Za-z_][A-Za-z0-9_]*)\s*->\s*([A-Za-z_][A-Za-z0-9_]*)\s*:\s*(.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex ZenAsyncRegex();

    [GeneratedRegex(@"^new\s+([A-Za-z_][A-Za-z0-9_]*)\s*\(", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ZenNewRegex();

    [GeneratedRegex(@"\btype\s*:\s*(NORMAL|REVERSE|HIGHLIGHT)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GitTypeRegex();

    [GeneratedRegex(@"^([A-Za-z0-9_]+)\s*\((.*)\)\s*\{?$", RegexOptions.CultureInvariant)]
    private static partial Regex C4CallRegex();

    [GeneratedRegex(@"""[^""]+""[?*+]?|'[^']+'[?*+]?|[A-Za-z0-9_\-]+[?*+]?", RegexOptions.CultureInvariant)]
    private static partial Regex RailroadTokenRegex();
}
