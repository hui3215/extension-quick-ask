using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.System;

namespace ExtensionQuickAsk.Services;

internal static class KeyboardShortcuts
{
    public static KeyChord SecondaryAction { get; } =
        KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.Enter);

    public static KeyChord CopyFullReply { get; } =
        KeyChordHelpers.FromModifiers(ctrl: true, shift: true, vkey: VirtualKey.C);

    public static KeyChord CopyLastCodeBlock { get; } =
        KeyChordHelpers.FromModifiers(ctrl: true, shift: true, vkey: VirtualKey.K);

    public static KeyChord PickCodeBlock { get; } =
        KeyChordHelpers.FromModifiers(ctrl: true, shift: true, vkey: VirtualKey.B);

    public static KeyChord PickImage { get; } =
        KeyChordHelpers.FromModifiers(ctrl: true, shift: true, vkey: VirtualKey.I);

    public static KeyChord CompressContext { get; } =
        KeyChordHelpers.FromModifiers(ctrl: true, shift: true, vkey: VirtualKey.U);

    public static KeyChord StopGeneration { get; } =
        KeyChordHelpers.FromModifiers(ctrl: true, shift: true, vkey: VirtualKey.S);

    public static KeyChord ContinueGeneration { get; } =
        KeyChordHelpers.FromModifiers(ctrl: true, shift: true, vkey: VirtualKey.G);

    public static KeyChord ToggleReasoning { get; } =
        KeyChordHelpers.FromModifiers(ctrl: true, shift: true, vkey: VirtualKey.T);

    public static KeyChord NewContextDivider { get; } =
        KeyChordHelpers.FromModifiers(ctrl: true, shift: true, vkey: VirtualKey.N);

    public static KeyChord NewQuickAsk { get; } =
        KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.N);

    public static KeyChord SwitchModel { get; } =
        KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.M);

    public static KeyChord OpenHistory { get; } =
        KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.H);

    public static KeyChord RegenerateOrRefresh { get; } =
        KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.R);

    public static KeyChord TogglePin { get; } =
        KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.P);

    public static KeyChord Rename { get; } =
        KeyChordHelpers.FromModifiers(vkey: VirtualKey.F2);

    public static KeyChord ToggleMultilineForm { get; } =
        KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.L);

    public static KeyChord AttachFile { get; } =
        KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.O);

    public static KeyChord AttachImage { get; } =
        KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.I);

    public static KeyChord OpenProviderConfig { get; } =
        KeyChordHelpers.FromModifiers(ctrl: true, shift: true, vkey: VirtualKey.P);

    public static KeyChord TestConnection { get; } =
        KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.T);

    public static KeyChord EditItem { get; } =
        KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.E);

    public static KeyChord ToggleEnable { get; } =
        KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.D);

    public static KeyChord ExtractMemory { get; } =
        KeyChordHelpers.FromModifiers(ctrl: true, shift: true, vkey: VirtualKey.M);

    public static KeyChord ExtractTodo { get; } =
        KeyChordHelpers.FromModifiers(ctrl: true, shift: true, vkey: VirtualKey.L);

    public static KeyChord ToggleWebSearch { get; } =
        KeyChordHelpers.FromModifiers(ctrl: true, shift: true, vkey: VirtualKey.W);

    public static KeyChord DeleteSession { get; } =
        KeyChordHelpers.FromModifiers(ctrl: true, vkey: VirtualKey.Delete);
}
