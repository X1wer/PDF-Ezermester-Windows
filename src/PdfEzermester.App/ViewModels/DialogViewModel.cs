// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;

namespace PdfEzermester.App.ViewModels;

/// <summary>One choice in a question with several answers (big buttons, one under the other).</summary>
public sealed record DialogChoice(string Text, int Index, ICommand Command);

/// <summary>
/// A question inside the window (no separate Windows dialog box): a message, an answer to type (text or password), or a
/// choice among big buttons.
/// </summary>
public sealed class DialogViewModel : ObservableObject
{
    private readonly TaskCompletionSource<(bool Ok, int Choice, string Input)> _done = new();
    private string _input;
    private string? _error;

    public DialogViewModel(string title, string text, string yesText, string? noText = null, bool danger = false,
        string? inputLabel = null, string input = "", bool password = false, bool multiline = false, IReadOnlyList<string>? choices = null)
    {
        Title = title;
        Text = text;
        YesText = yesText;
        NoText = noText;
        IsDanger = danger;
        InputLabel = inputLabel;
        _input = input;
        IsPassword = password;
        IsMultiline = multiline;
        YesCommand = new RelayCommand(() => Finish(true, -1), () => !HasInput || IsPassword || Input.Trim().Length > 0);
        NoCommand = new RelayCommand(() => Finish(false, -1));
        Choices = (choices ?? []).Select((c, i) => new DialogChoice(c, i, new RelayCommand(() => Finish(true, i)))).ToList();
    }

    public string Title { get; }

    public string Text { get; }

    public string YesText { get; }

    public string? NoText { get; }

    public bool HasNo => NoText is not null;

    public bool IsDanger { get; }

    public string? InputLabel { get; }

    public bool HasInput => InputLabel is not null;

    public bool HasTextInput => HasInput && !IsPassword;

    public bool IsPassword { get; }

    public bool IsMultiline { get; }

    public IReadOnlyList<DialogChoice> Choices { get; }

    public bool HasChoices => Choices.Count > 0;

    /// <summary>The main button is hidden when the answer is one of the choices.</summary>
    public bool HasYes => !HasChoices;

    public string Input
    {
        get => _input;
        set => Set(ref _input, value);
    }

    /// <summary>Shown in red under the text (for example: wrong password).</summary>
    public string? Error
    {
        get => _error;
        set => Set(ref _error, value);
    }

    public ICommand YesCommand { get; }

    public ICommand NoCommand { get; }

    public Task<(bool Ok, int Choice, string Input)> Result => _done.Task;

    private void Finish(bool ok, int choice) => _done.TrySetResult((ok, choice, Input));

    public void Cancel() => Finish(false, -1);
}

/// <summary>The signature pad: the view draws, this keeps the answer.</summary>
public sealed class SignatureViewModel : ObservableObject
{
    private readonly TaskCompletionSource<(byte[]? Png, bool Remember)> _done = new();
    private bool _remember;

    public SignatureViewModel(bool hasSaved, bool remember)
    {
        HasSaved = hasSaved;
        _remember = remember;
        CancelCommand = new RelayCommand(() => _done.TrySetResult((null, false)));
    }

    /// <summary>A signature was kept from an earlier time (the edit tool offers it before opening the pad).</summary>
    public bool HasSaved { get; }

    public bool Remember
    {
        get => _remember;
        set => Set(ref _remember, value);
    }

    public ICommand CancelCommand { get; }

    public Task<(byte[]? Png, bool Remember)> Result => _done.Task;

    public void Complete(byte[]? png) => _done.TrySetResult((png, Remember));
}
