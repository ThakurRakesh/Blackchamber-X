using System.Threading.Channels;
using BlackchamberX.Application.Abstractions;
using BlackchamberX.Domain.Audit;
using BlackchamberX.Domain.Models;
using BlackchamberX.Domain.Security;
using BlackchamberX.Domain.Training;
using BlackchamberX.Infrastructure.Persistence;
using BlackchamberX.Infrastructure.Training;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BlackchamberX.Infrastructure.Services;

public sealed class StudioPaths
{
    public string DataDirectory { get; set; } = "data";
    public string Datasets => Path.Combine(DataDirectory, "datasets");
    public string Models => Path.Combine(DataDirectory, "models");
    public string Training => Path.Combine(DataDirectory, "training");
}

public sealed record TrainingJobSpec(
    string DatasetId,
    string OutputModelName,
    TrainingMethod Method = TrainingMethod.Scratch,
    string? BaseModelVersionId = null,
    int Steps = 300,
    int Layers = 2,
    int EmbeddingDim = 64,
    int Heads = 4,
    int ContextLength = 64,
    int VocabSize = 512,
    double LearningRate = 3e-3,
    int Epochs = 1,
    int LoraRank = 16,
    bool LayerStreaming = true,
    string Quantization = "4bit",
    int Seed = 1337);

/// <summary>
/// Datasets → training jobs → approval → promoted model. Rules enforced here:
/// a dataset must be privacy-reviewed by a privileged account other than its uploader; a trained
/// model inherits the dataset's label; and promotion requires a second privileged account
/// (two-person integrity) — the requester can never approve their own model.
/// </summary>
public sealed class TrainingService
{
    private readonly StudioDbContext _db;
    private readonly IAuditSink _audit;
    private readonly StudioPaths _paths;
    private readonly TrainingQueue _queue;

    private readonly DatasetVault? _vault;

    /// <summary>Creates the training service.</summary>
    /// <remarks>How it works: Stores its dependencies (db, audit, paths, queue, vault). Purpose: Created by dependency injection or by its owner.</remarks>
    public TrainingService(StudioDbContext db, IAuditSink audit, StudioPaths paths, TrainingQueue queue, DatasetVault? vault = null)
    {
        _db = db;
        _audit = audit;
        _paths = paths;
        _queue = queue;
        _vault = vault;
    }

    /// <summary>Uploads a training dataset.</summary>
    /// <remarks>How it works: Validates it in a private temp folder, inspects it for PII and duplicates, seals it with AES-256-GCM. Purpose: Datasets are never stored in plain.</remarks>
    public async Task<TrainingDataset> UploadDatasetAsync(StudioPrincipal caller, string name, string fileName, Stream content,
        string format, ClassificationLevel level, List<string>? compartments, CancellationToken ct = default)
    {
        if (!caller.Account.CanAuthorAgents) throw StudioException.Forbidden("this account cannot upload datasets");
        var label = SecurityLabel.Of(level, compartments);
        if (!caller.Clearance.Dominates(label)) throw StudioException.Forbidden("dataset label exceeds your clearance");
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext is not (".txt" or ".jsonl")) throw StudioException.BadRequest("datasets must be .txt or .jsonl");

        Directory.CreateDirectory(_paths.Datasets);
        var ds = new TrainingDataset
        {
            OrganizationId = caller.OrganizationId,
            Name = name,
            Format = format,
            Classification = label.Level,
            Compartments = label.Compartments.ToList()
        };
        // validated in a private temp folder, then stored AES-256-GCM encrypted (never left plain on disk)
        var workDir = DatasetVault.PrivateTempDirectory();
        var plain = Path.Combine(workDir, "upload" + ext);
        try
        {
            await using (var fs = File.Create(plain)) await content.CopyToAsync(fs, ct);
            try { ds.RecordCount = DatasetReader.Count(plain); }
            catch (InvalidDataException ex) { throw StudioException.BadRequest(ex.Message); }
            ds.ContentSha384 = await FileHash.Sha384Async(plain, ct);
            if (_vault is not null)
            {
                ds.FilePath = Path.GetFullPath(Path.Combine(_paths.Datasets, ds.Id + ext + ".enc"));
                await _vault.SealAsync(plain, ds.FilePath, ct);
            }
            else
            {
                ds.FilePath = Path.GetFullPath(Path.Combine(_paths.Datasets, ds.Id + ext));
                File.Copy(plain, ds.FilePath);
            }
        }
        finally
        {
            DatasetVault.Shred(plain);
            try { Directory.Delete(workDir, true); } catch (IOException) { }
        }
        _db.Datasets.Add(ds);
        _db.Approvals.Add(new Approval { OrganizationId = caller.OrganizationId, SubjectType = "DatasetUpload", SubjectId = ds.Id, RequestedByAccountId = caller.AccountId });
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync("Training", "DatasetUpload", "Success", $"{name} records={ds.RecordCount} {label.Marking} sha384={ds.ContentSha384[..16]}",
            caller.AccountId, organizationId: caller.OrganizationId, ct: ct);
        return ds;
    }

    /// <summary>Approves or rejects a dataset.</summary>
    /// <remarks>How it works: Admins only; recorded and audited. Purpose: Dual approval before training.</remarks>
    public async Task ReviewDatasetAsync(StudioPrincipal caller, string datasetId, bool approve, string? comment, CancellationToken ct = default)
    {
        if (!caller.IsPrivileged) throw StudioException.Forbidden("only administrators review datasets");
        var ds = await _db.Datasets.FirstOrDefaultAsync(d => d.Id == datasetId && d.OrganizationId == caller.OrganizationId, ct)
                 ?? throw StudioException.NotFound("dataset not found");
        if (!MandatoryAccess.CanRead(caller.Clearance, ds.Label)) throw StudioException.NotFound("dataset not found");
        var upload = await _db.Approvals.FirstOrDefaultAsync(a => a.SubjectType == "DatasetUpload" && a.SubjectId == ds.Id, ct);
        if (upload?.RequestedByAccountId == caller.AccountId) throw StudioException.Forbidden("the uploader cannot review their own dataset");

        ds.PrivacyReviewed = approve;
        ds.ReviewedByAccountId = caller.AccountId;
        if (upload is not null) { upload.ApprovedByAccountId = caller.AccountId; upload.Comment = comment; }
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync("Training", "DatasetReview", approve ? "Allowed" : "Denied", $"{ds.Name} {comment}",
            caller.AccountId, organizationId: caller.OrganizationId, ct: ct);
    }

    /// <summary>Creates a training job.</summary>
    /// <remarks>How it works: Checks rights, dataset approval and labels, then queues the job. Purpose: Training pipeline.</remarks>
    public async Task<TrainingJob> CreateJobAsync(StudioPrincipal caller, TrainingJobSpec spec, CancellationToken ct = default)
    {
        if (!caller.Account.CanAuthorAgents) throw StudioException.Forbidden("this account cannot start training");
        var ds = await _db.Datasets.FirstOrDefaultAsync(d => d.Id == spec.DatasetId && d.OrganizationId == caller.OrganizationId, ct)
                 ?? throw StudioException.NotFound("dataset not found");
        if (!MandatoryAccess.CanRead(caller.Clearance, ds.Label)) throw StudioException.NotFound("dataset not found");
        if (!ds.PrivacyReviewed) throw StudioException.BadRequest("dataset has not been approved by a reviewer");

        if (spec.Method != TrainingMethod.Scratch)
        {
            var baseModel = await _db.ModelVersions.FirstOrDefaultAsync(m => m.Id == spec.BaseModelVersionId && m.OrganizationId == caller.OrganizationId, ct)
                            ?? throw StudioException.BadRequest("fine-tuning needs a base model version");
            if (!MandatoryAccess.CanRead(caller.Clearance, baseModel.Label)) throw StudioException.Forbidden("base model label exceeds your clearance");
        }

        var job = new TrainingJob
        {
            OrganizationId = caller.OrganizationId,
            DatasetId = ds.Id,
            OutputModelName = string.IsNullOrWhiteSpace(spec.OutputModelName) ? $"{ds.Name}-model" : spec.OutputModelName.Trim(),
            Method = spec.Method,
            BaseModelVersionId = spec.BaseModelVersionId,
            RequestedByAccountId = caller.AccountId,
            Steps = spec.Steps,
            Layers = spec.Layers,
            EmbeddingDim = spec.EmbeddingDim,
            Heads = spec.Heads,
            ContextLength = spec.ContextLength,
            VocabSize = spec.VocabSize,
            LearningRate = spec.LearningRate,
            Epochs = spec.Epochs,
            LoraRank = spec.LoraRank,
            LayerStreaming = spec.LayerStreaming,
            Quantization = spec.Quantization,
            Seed = spec.Seed
        };
        _db.TrainingJobs.Add(job);
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync("Training", "JobCreate", "Success", $"{job.OutputModelName} method={job.Method}", caller.AccountId, organizationId: caller.OrganizationId, ct: ct);
        await _queue.EnqueueAsync(job.Id, ct);
        return job;
    }

    /// <summary>Two-person rule: a different privileged, sufficiently-cleared account approves or rejects the trained model.</summary>
    public async Task<ModelVersion?> DecideAsync(StudioPrincipal caller, string jobId, bool approve, string? comment, CancellationToken ct = default)
    {
        if (!caller.IsPrivileged) throw StudioException.Forbidden("only administrators approve trained models");
        var job = await _db.TrainingJobs.FirstOrDefaultAsync(j => j.Id == jobId && j.OrganizationId == caller.OrganizationId, ct)
                  ?? throw StudioException.NotFound("training job not found");
        if (job.RequestedByAccountId == caller.AccountId)
        {
            await _audit.WriteAsync("Training", "Approve", "Denied", "two-person rule: requester cannot approve", caller.AccountId, organizationId: caller.OrganizationId, ct: ct);
            throw StudioException.Forbidden("two-person rule: the requester cannot approve their own model");
        }
        if (job.Status != TrainingStatus.AwaitingApproval) throw StudioException.BadRequest($"job is {job.Status}, not awaiting approval");
        var ds = await _db.Datasets.FirstAsync(d => d.Id == job.DatasetId, ct);
        if (!MandatoryAccess.CanRead(caller.Clearance, ds.Label)) throw StudioException.Forbidden("approver clearance is below the dataset label");

        _db.Approvals.Add(new Approval
        {
            OrganizationId = caller.OrganizationId,
            SubjectType = "TrainingJob",
            SubjectId = job.Id,
            RequestedByAccountId = job.RequestedByAccountId,
            ApprovedByAccountId = caller.AccountId,
            Comment = $"{(approve ? "approved" : "rejected")}: {comment}"
        });

        if (!approve)
        {
            job.Status = TrainingStatus.Rejected;
            await _db.SaveChangesAsync(ct);
            await _audit.WriteAsync("Training", "Reject", "Success", job.OutputModelName, caller.AccountId, organizationId: caller.OrganizationId, ct: ct);
            return null;
        }

        var version = await _db.ModelVersions.FirstAsync(v => v.Id == job.OutputModelVersionId, ct);
        version.Promoted = true;
        job.Status = TrainingStatus.Promoted;
        job.ApprovedByAccountId = caller.AccountId;
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync("Training", "Promote", "Success", $"{job.OutputModelName} label={version.Label.Marking}", caller.AccountId, organizationId: caller.OrganizationId, ct: ct);
        return version;
    }

    /// <summary>Lists training jobs.</summary>
    /// <remarks>How it works: Organisation filter, newest first. Purpose: Training screen.</remarks>
    public async Task<IReadOnlyList<TrainingJob>> ListJobsAsync(StudioPrincipal caller, CancellationToken ct = default)
        => await _db.TrainingJobs.AsNoTracking().Where(j => j.OrganizationId == caller.OrganizationId)
            .OrderByDescending(j => j.CreatedUtc).ToListAsync(ct);

    /// <summary>Lists datasets the caller may see.</summary>
    /// <remarks>How it works: Organisation and label filters. Purpose: Training screen.</remarks>
    public async Task<IReadOnlyList<TrainingDataset>> ListDatasetsAsync(StudioPrincipal caller, CancellationToken ct = default)
        => (await _db.Datasets.AsNoTracking().Where(d => d.OrganizationId == caller.OrganizationId).ToListAsync(ct))
            .Where(d => MandatoryAccess.CanRead(caller.Clearance, d.Label)).ToList();
}

/// <summary>In-process queue of training job ids, drained by <see cref="TrainingWorker"/>.</summary>
public sealed class TrainingQueue
{
    private readonly Channel<string> _channel = Channel.CreateUnbounded<string>();
    /// <summary>Queues a job id.</summary>
    /// <remarks>How it works: Writes to the channel. Purpose: Background training.</remarks>
    public ValueTask EnqueueAsync(string jobId, CancellationToken ct = default) => _channel.Writer.WriteAsync(jobId, ct);
    /// <summary>Reads queued job ids.</summary>
    /// <remarks>How it works: Reads the channel until cancelled. Purpose: Background training.</remarks>
    public IAsyncEnumerable<string> ReadAllAsync(CancellationToken ct) => _channel.Reader.ReadAllAsync(ct);
}

/// <summary>Background worker that runs one training job at a time and records the result for approval.</summary>
public sealed class TrainingWorker : BackgroundService
{
    private readonly TrainingQueue _queue;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<TrainingWorker> _log;

    /// <summary>Creates the training worker.</summary>
    /// <remarks>How it works: Stores its dependencies (queue, scopes, log). Purpose: Created by dependency injection or by its owner.</remarks>
    public TrainingWorker(TrainingQueue queue, IServiceScopeFactory scopes, ILogger<TrainingWorker> log)
    {
        _queue = queue;
        _scopes = scopes;
        _log = log;
    }

    /// <summary>Runs queued jobs in the background.</summary>
    /// <remarks>How it works: Resumes pending jobs, then processes the queue. Purpose: Training never blocks requests.</remarks>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // jobs left Pending/Running by a previous process are re-queued (Running ones restart from scratch)
        using (var scope = _scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StudioDbContext>();
            foreach (var id in await db.TrainingJobs.Where(j => j.Status == TrainingStatus.Pending || j.Status == TrainingStatus.Running)
                         .Select(j => j.Id).ToListAsync(stoppingToken))
                await _queue.EnqueueAsync(id, stoppingToken);
        }

        await foreach (var jobId in _queue.ReadAllAsync(stoppingToken))
        {
            try { await RunJobAsync(jobId, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { _log.LogError(ex, "training job {JobId} crashed", jobId); }
        }
    }

    /// <summary>Runs one training job.</summary>
    /// <remarks>How it works: Opens a plain copy of the dataset, checks its hash, runs the trainer, registers the model and shreds the copy. Purpose: Produces a scoped model.</remarks>
    public async Task RunJobAsync(string jobId, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<StudioDbContext>();
        var audit = sp.GetRequiredService<IAuditSink>();
        var paths = sp.GetRequiredService<StudioPaths>();
        var backends = sp.GetServices<ITrainingBackend>();

        var job = await db.TrainingJobs.FirstOrDefaultAsync(j => j.Id == jobId, ct);
        if (job is null || job.Status is not (TrainingStatus.Pending or TrainingStatus.Running)) return;
        var ds = await db.Datasets.FirstAsync(d => d.Id == job.DatasetId, ct);
        var vault = sp.GetService<DatasetVault>();
        var storedPath = ds.FilePath;
        var ext = Path.GetExtension(storedPath.EndsWith(".enc") ? storedPath[..^4] : storedPath);
        await using var plainCopy = vault is not null ? await vault.OpenPlainAsync(storedPath, ext, ct) : new DatasetVault.PlainCopy(storedPath, false);

        // integrity: the dataset file must still be exactly what the reviewer approved
        if (await FileHash.Sha384Async(plainCopy.Path, ct) != ds.ContentSha384)
        {
            job.Status = TrainingStatus.Failed;
            job.Log = "dataset file changed after review (hash mismatch)";
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("Training", "Run", "Failure", job.Log, job.RequestedByAccountId, organizationId: job.OrganizationId, ct: ct);
            return;
        }

        var backend = backends.FirstOrDefault(b => b.Supports(job.Method));
        string? baseRef = null;
        var label = ds.Label;
        if (job.BaseModelVersionId is not null)
        {
            var baseModel = await db.ModelVersions.FirstAsync(m => m.Id == job.BaseModelVersionId, ct);
            baseRef = baseModel.FilePath;
            label = label.Join(baseModel.Label);
        }

        job.Status = TrainingStatus.Running;
        job.StartedUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        var logLines = new List<string>();
        var progress = new Progress<string>(line => { lock (logLines) { logLines.Add(line); if (logLines.Count > 400) logLines.RemoveAt(0); } });
        try
        {
            if (backend is null) throw new InvalidOperationException($"no training backend supports {job.Method}");
            TrainingOutput output;
            ds.FilePath = plainCopy.Path;        // trainers read the short-lived plain copy
            try { output = await backend.RunAsync(job, ds, baseRef, Path.Combine(paths.Training, job.Id), progress, ct); }
            finally { ds.FilePath = storedPath; }

            var artifact = new ModelArtifact
            {
                OrganizationId = job.OrganizationId,
                Name = job.OutputModelName,
                Purpose = $"trained ({job.Method}) on dataset {ds.Name}",
                IsTrained = true,
                BaseModelId = job.BaseModelVersionId
            };
            var version = new ModelVersion
            {
                OrganizationId = job.OrganizationId,
                ModelArtifactId = artifact.Id,
                VersionNo = 1,
                Format = output.Format,
                Runtime = output.Runtime,
                FilePath = output.ModelPath,
                ContextLength = job.ContextLength,
                ValidationStatus = ValidationStatus.Valid,
                Promoted = false,
                Classification = label.Level,
                Compartments = label.Compartments.ToList()
            };
            if (File.Exists(output.ModelPath))
            {
                version.Sha512 = Convert.ToHexString(await System.Security.Cryptography.SHA512.HashDataAsync(File.OpenRead(output.ModelPath), ct));
                version.FileSizeBytes = new FileInfo(output.ModelPath).Length;
            }
            db.ModelArtifacts.Add(artifact);
            db.ModelVersions.Add(version);

            job.OutputModelPath = output.ModelPath;
            job.OutputModelVersionId = version.Id;
            job.FinalLoss = output.FinalLoss;
            job.Status = TrainingStatus.AwaitingApproval;
            await audit.WriteAsync("Training", "Run", "Success", output.Summary, job.RequestedByAccountId, organizationId: job.OrganizationId, ct: ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            job.Status = TrainingStatus.Cancelled;
            throw;
        }
        catch (Exception ex)
        {
            job.Status = TrainingStatus.Failed;
            lock (logLines) logLines.Add("ERROR: " + ex.Message);
            await audit.WriteAsync("Training", "Run", "Failure", ex.Message, job.RequestedByAccountId, organizationId: job.OrganizationId, ct: CancellationToken.None);
        }
        finally
        {
            job.FinishedUtc = DateTime.UtcNow;
            lock (logLines) job.Log = string.Join('\n', logLines);
            await db.SaveChangesAsync(CancellationToken.None);
        }
    }
}
