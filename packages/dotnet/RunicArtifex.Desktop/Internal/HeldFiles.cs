namespace RunicArtifex.Desktop.Internal;

// A file a run creates and holds open without sharing while it uses the folder the file is in (sdk#1490): no other process
// can open it so meanwhile (FileShare.None: a share mode on Windows, an exclusive flock(2) on Linux and macOS), so a
// sweep that can open it so knows that no run uses the folder any more. On Windows creating the file and taking its
// share mode are one step. Elsewhere they are two, open(2) and flock(2), between which another run's sweep could find the
// file, lock it first and delete the folder of a run that is just starting; so there the file is created and locked
// under another name and only then given its own, which no process ever sees free while its run lives. Linked into
// RunicArtifex.Application.Views.CsWebUi.
internal static class HeldFiles
{
    private const string PendingSuffix = ".pending";

    // Creates the file, which must not exist, and returns it held. Its folder must be one only this user can change.
    internal static FileStream Create(string path)
    {
        if (OperatingSystem.IsWindows()) return new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        var pending = path + PendingSuffix;
        var file = new FileStream(pending, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        try
        {
            // The same file under its name: the lock stays with the open file.
            File.Move(pending, path);
            return file;
        }
        catch
        {
            file.Dispose();
            try { File.Delete(pending); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }
}
