namespace Skiamator.Document;

public enum Severity { Info, Warning, Error }

public sealed record Diagnostic(Severity Severity, string Path, string Message)
{
    public override string ToString() => $"{Severity.ToString().ToLowerInvariant()}: {Path}: {Message}";
}

public sealed class Diagnostics : List<Diagnostic>
{
    public void Error(string path, string message) => Add(new(Severity.Error, path, message));
    public void Warn(string path, string message) => Add(new(Severity.Warning, path, message));
    public void Info(string path, string message) => Add(new(Severity.Info, path, message));
    public bool HasErrors => this.Any(d => d.Severity == Severity.Error);
}

public sealed class SceneDocumentException(string message, IReadOnlyList<Diagnostic> diagnostics)
    : Exception(message + Environment.NewLine + string.Join(Environment.NewLine, diagnostics.Select(d => "  " + d)))
{
    public IReadOnlyList<Diagnostic> Diagnostics { get; } = diagnostics;
}
