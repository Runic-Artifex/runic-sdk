using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.ReactiveUI;

namespace NotesReactiveViews;

public sealed partial class HomeView : ReactiveRaxView<HomeViewModel>;
public sealed partial class DocumentView : ReactiveRaxView<DocumentViewModel>;
public sealed partial class EditorView : ReactiveRaxView<EditorViewModel>;
[RaxViewContract("compact")]
public sealed partial class CompactEditorView : ReactiveRaxView<EditorViewModel>;
public sealed partial class PreviewView : ReactiveRaxView<PreviewViewModel>;
public sealed partial class PinnedNoteView : ReactiveRaxView<PinnedNoteViewModel>;
public sealed partial class PinnedTaskView : ReactiveRaxView<PinnedTaskViewModel>;
