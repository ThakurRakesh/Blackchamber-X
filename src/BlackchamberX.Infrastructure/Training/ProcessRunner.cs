using System.Diagnostics;

namespace BlackchamberX.Infrastructure.Training;

public sealed record ProcessResult(int ExitCode, string LastLines);

/// <summary>Runs an external tool with an explicit argument list (no shell, so no injection via arguments).</summary>
public interface IProcessRunner
{
    Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> args, string workingDir,
        IReadOnlyDictionary<string, string>? env, IProgress<string>? log, CancellationToken ct);
}

public sealed class ProcessRunner : IProcessRunner
{
    /// <summary>Runs an external program and collects its output.</summary>
    /// <remarks>How it works: Starts it with arguments and environment, streams lines to the log, supports cancellation. Purpose: Optional external trainers.</remarks>
    public async Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> args, string workingDir,
        IReadOnlyDictionary<string, string>? env, IProgress<string>? log, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        if (env is not null) foreach (var (k, v) in env) psi.Environment[k] = v;

        var tail = new Queue<string>();
        void OnLine(string? line)
        {
            if (line is null) return;
            log?.Report(line);
            lock (tail)
            {
                tail.Enqueue(line);
                if (tail.Count > 40) tail.Dequeue();
            }
        }

        using var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        p.OutputDataReceived += (_, e) => OnLine(e.Data);
        p.ErrorDataReceived += (_, e) => OnLine(e.Data);
        try
        {
            if (!p.Start()) return new ProcessResult(-1, $"could not start {fileName}");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            return new ProcessResult(-1, $"{fileName} not found: {ex.Message}");
        }
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        try
        {
            await p.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(entireProcessTree: true); } catch { /* already gone */ }
            throw;
        }
        lock (tail) return new ProcessResult(p.ExitCode, string.Join('\n', tail));
    }
}
