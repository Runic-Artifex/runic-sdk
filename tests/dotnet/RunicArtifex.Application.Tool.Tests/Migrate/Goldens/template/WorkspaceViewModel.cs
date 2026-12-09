using ReactiveUI;
using ReactiveUI.Primitives;
using System.ComponentModel;
using RunicArtifex.Application.Views;
using RunicArtifex.Translations;

namespace Notes;

public interface IWorkspacePage { }

public sealed class WorkspaceViewModel : ReactiveObject, IDisposable
{
    private IWorkspacePage _main;
    private readonly IRaxWindowLocale _locale;
    private string _language;

    // The Window runs these commands in its model turns, and AddRaxReactiveModelContext
    // makes ReactiveUI deliver their notifications there, ordered with Bridge replies,
    // so a command needs no scheduler argument. The generated Bridge logs a command's
    // unexpected exception, and a command needs disposing only when its canExecute
    // observes an object that outlives this ViewModel, so these need neither.
    public WorkspaceViewModel(WelcomeViewModel welcome, CounterViewModel counter,
        IRaxApplicationLocale application, IRaxWindowLocale locale, TranslationContext translations)
    {
        _main = welcome;
        ShowWelcomeCommand = ReactiveCommand.Create(() => { Main = welcome; });
        ShowCounterCommand = ReactiveCommand.Create(() => { Main = counter; });
        // The Window follows the application's language; Language shows it to the page's language list.
        _locale = locale;
        _language = locale.Locale ?? AppTextCatalog.DefaultLocale;
        _locale.PropertyChanged += OnLocaleChanged;
        // The page asks for one of the catalog's languages; the application owns it. The C# catalog switches first, then
        // every Window. A language the catalog does not have is ignored.
        ChooseLanguageCommand = ReactiveCommand.CreateFromTask<string>(async (language, token) =>
        {
            if (WorkspaceServices.SupportedLanguage(translations, language) is { } supported)
                await application.SetLocaleAsync(supported, token);
        });
    }

    public IWorkspacePage Main
    {
        get => _main;
        private set => this.RaiseAndSetIfChanged(ref _main, value);
    }

    public ReactiveCommand<RxVoid, RxVoid> ShowWelcomeCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> ShowCounterCommand { get; }

    // The language every Window shows, such as "en" or "de".
    public string Language
    {
        get => _language;
        private set => this.RaiseAndSetIfChanged(ref _language, value);
    }

    public ReactiveCommand<string, RxVoid> ChooseLanguageCommand { get; }

    // Raised in a turn of this Window's model context when the application's language reaches it.
    private void OnLocaleChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IRaxWindowLocale.Locale)) Language = _locale.Locale ?? AppTextCatalog.DefaultLocale;
    }

    public void Dispose() => _locale.PropertyChanged -= OnLocaleChanged;
}

public sealed class WelcomeViewModel : ReactiveObject, IWorkspacePage
{
    // A text reference of the catalog (Frontend/translations): the page shows it in the Window's language.
    public TranslationReference Greeting { get; } = AppText.References.welcome_greeting();
}

public sealed class CounterViewModel : ReactiveObject, IWorkspacePage
{
    private int _count;
    private int _step = 1;
    private string _label = "Clicks";

    public CounterViewModel() =>
        IncrementCommand = ReactiveCommand.Create(() => { Count += Step; });

    // As for any MVVM View, the setter's accessibility decides what the web
    // frontend may set: Count is read-only state, Step is a form field, so the
    // generated client has setStep but no setCount.
    public int Count
    {
        get => _count;
        private set => this.RaiseAndSetIfChanged(ref _count, value);
    }

    public int Step
    {
        get => _step;
        set => this.RaiseAndSetIfChanged(ref _step, value);
    }

    // A text form field: the page edits it with the same field binding as Step.
    public string Label
    {
        get => _label;
        set => this.RaiseAndSetIfChanged(ref _label, value);
    }

    public ReactiveCommand<RxVoid, RxVoid> IncrementCommand { get; }
}
