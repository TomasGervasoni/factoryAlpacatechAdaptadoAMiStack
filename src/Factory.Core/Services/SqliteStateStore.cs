namespace Factory.Core.Services;

using Factory.Core.Abstractions;
using Factory.Core.Models;
using Microsoft.Data.Sqlite;
using Dapper;
using System.Text.Json;

public class SqliteStateStore : IStateStore
{
    private readonly string _connectionString;
    private readonly JsonSerializerOptions _jsonOptions = new() { PropertyNameCaseInsensitive = true };

    public SqliteStateStore(string databasePath)
    {
        _connectionString = $"Data Source={databasePath};Cache=Shared";
        InitializeDatabase();
    }

    private void InitializeDatabase()
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();

        var cmd = connection.CreateCommand();
        cmd.CommandText = @"
            CREATE TABLE IF NOT EXISTS runs (
                id TEXT PRIMARY KEY,
                feature_id TEXT NOT NULL,
                current_phase INTEGER NOT NULL,
                status INTEGER NOT NULL,
                started_at TEXT NOT NULL,
                completed_at TEXT,
                spec_path TEXT,
                plan_path TEXT,
                review_path TEXT,
                verify_path TEXT,
                ship_path TEXT,
                learn_path TEXT,
                metadata TEXT,
                repo_path TEXT
            );
            CREATE INDEX IF NOT EXISTS idx_runs_feature ON runs(feature_id);
            CREATE INDEX IF NOT EXISTS idx_runs_status ON runs(status);";
        cmd.ExecuteNonQuery();

        // Migration: add repo_path column if it doesn't exist
        EnsureRepoPathColumn(connection);
    }

    private void EnsureRepoPathColumn(SqliteConnection connection)
    {
        var checkCmd = connection.CreateCommand();
        checkCmd.CommandText = "PRAGMA table_info(runs)";
        using var reader = checkCmd.ExecuteReader();
        bool hasRepoPath = false;
        while (reader.Read())
        {
            if (reader.GetString(1) == "repo_path")
            {
                hasRepoPath = true;
                break;
            }
        }
        reader.Close();

        if (!hasRepoPath)
        {
            var alterCmd = connection.CreateCommand();
            alterCmd.CommandText = "ALTER TABLE runs ADD COLUMN repo_path TEXT";
            alterCmd.ExecuteNonQuery();
        }
    }

    public async Task<Run> CreateRunAsync(string featureId, string? repoPath = null, CancellationToken ct = default)
    {
        var run = new Run(
            Id: Guid.NewGuid().ToString("N")[..12],
            FeatureId: featureId,
            CurrentPhase: RunPhase.Spec,
            Status: RunStatus.Pending,
            StartedAt: DateTime.UtcNow,
            CompletedAt: null,
            SpecPath: null,
            PlanPath: null,
            ReviewPath: null,
            VerifyPath: null,
            ShipPath: null,
            LearnPath: null,
            Metadata: new Dictionary<string, object>(),
            RepoPath: repoPath
        );

        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct);

        var sql = @"
            INSERT INTO runs (id, feature_id, current_phase, status, started_at, completed_at, spec_path, plan_path, review_path, verify_path, ship_path, learn_path, metadata, repo_path)
            VALUES (@id, @feature_id, @current_phase, @status, @started_at, @completed_at, @spec_path, @plan_path, @review_path, @verify_path, @ship_path, @learn_path, @metadata, @repo_path)";

        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@id", run.Id);
        cmd.Parameters.AddWithValue("@feature_id", run.FeatureId);
        cmd.Parameters.AddWithValue("@current_phase", (int)run.CurrentPhase);
        cmd.Parameters.AddWithValue("@status", (int)run.Status);
        cmd.Parameters.AddWithValue("@started_at", run.StartedAt.ToString("o"));
        cmd.Parameters.AddWithValue("@completed_at", DBNull.Value);
        cmd.Parameters.AddWithValue("@spec_path", DBNull.Value);
        cmd.Parameters.AddWithValue("@plan_path", DBNull.Value);
        cmd.Parameters.AddWithValue("@review_path", DBNull.Value);
        cmd.Parameters.AddWithValue("@verify_path", DBNull.Value);
        cmd.Parameters.AddWithValue("@ship_path", DBNull.Value);
        cmd.Parameters.AddWithValue("@learn_path", DBNull.Value);
        cmd.Parameters.AddWithValue("@metadata", JsonSerializer.Serialize(run.Metadata, _jsonOptions));
        cmd.Parameters.AddWithValue("@repo_path", run.RepoPath ?? (object)DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);

        return run;
    }

    public async Task<Run?> GetRunAsync(string runId, CancellationToken ct = default)
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct);

        var sql = "SELECT * FROM runs WHERE id = @id";
        var row = await connection.QueryFirstOrDefaultAsync<dynamic>(sql, new { id = runId });

        if (row == null) return null;

        return MapRowToRun(row);
    }

    public async Task<Run> UpdateRunAsync(Run run, CancellationToken ct = default)
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct);

        var sql = @"
            UPDATE runs SET
                current_phase = @current_phase,
                status = @status,
                completed_at = @completed_at,
                spec_path = @spec_path,
                plan_path = @plan_path,
                review_path = @review_path,
                verify_path = @verify_path,
                ship_path = @ship_path,
                learn_path = @learn_path,
                metadata = @metadata,
                repo_path = @repo_path
            WHERE id = @id";

        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@id", run.Id);
        cmd.Parameters.AddWithValue("@current_phase", (int)run.CurrentPhase);
        cmd.Parameters.AddWithValue("@status", (int)run.Status);
        cmd.Parameters.AddWithValue("@completed_at", run.CompletedAt?.ToString("o") ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@spec_path", run.SpecPath ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@plan_path", run.PlanPath ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@review_path", run.ReviewPath ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@verify_path", run.VerifyPath ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@ship_path", run.ShipPath ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@learn_path", run.LearnPath ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@metadata", JsonSerializer.Serialize(run.Metadata, _jsonOptions));
        cmd.Parameters.AddWithValue("@repo_path", run.RepoPath ?? (object)DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);

        return run;
    }

    public async Task<IReadOnlyList<Run>> GetRunsAsync(string? featureId = null, RunStatus? status = null, CancellationToken ct = default)
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct);

        var sql = "SELECT * FROM runs WHERE 1=1";
        var parameters = new DynamicParameters();

        if (featureId != null)
        {
            sql += " AND feature_id = @featureId";
            parameters.Add("featureId", featureId);
        }

        if (status.HasValue)
        {
            sql += " AND status = @status";
            parameters.Add("status", (int)status.Value);
        }

        sql += " ORDER BY started_at DESC";

        var rows = await connection.QueryAsync<dynamic>(sql, parameters);
        return rows.Select(MapRowToRun).ToList();
    }

    public async Task<PhaseResult> SavePhaseResultAsync(string runId, RunPhase phase, PhaseResult result, CancellationToken ct = default)
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct);

        var sql = @"
            CREATE TABLE IF NOT EXISTS phase_results (
                run_id TEXT NOT NULL,
                phase INTEGER NOT NULL,
                success INTEGER NOT NULL,
                output_path TEXT,
                error_message TEXT,
                duration_ticks INTEGER NOT NULL,
                artifacts TEXT,
                PRIMARY KEY (run_id, phase)
            )";
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync(ct);

        var insertSql = @"
            INSERT OR REPLACE INTO phase_results (run_id, phase, success, output_path, error_message, duration_ticks, artifacts)
            VALUES (@run_id, @phase, @success, @output_path, @error_message, @duration_ticks, @artifacts)";

        using var insertCmd = connection.CreateCommand();
        insertCmd.CommandText = insertSql;
        insertCmd.Parameters.AddWithValue("@run_id", runId);
        insertCmd.Parameters.AddWithValue("@phase", (int)phase);
        insertCmd.Parameters.AddWithValue("@success", result.Success ? 1 : 0);
        insertCmd.Parameters.AddWithValue("@output_path", result.OutputPath ?? (object)DBNull.Value);
        insertCmd.Parameters.AddWithValue("@error_message", result.ErrorMessage ?? (object)DBNull.Value);
        insertCmd.Parameters.AddWithValue("@duration_ticks", result.Duration.Ticks);
        insertCmd.Parameters.AddWithValue("@artifacts", JsonSerializer.Serialize(result.Artifacts, _jsonOptions));
        await insertCmd.ExecuteNonQueryAsync(ct);

        return result;
    }

    public async Task<PhaseResult?> GetPhaseResultAsync(string runId, RunPhase phase, CancellationToken ct = default)
    {
        using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct);

        var sql = "SELECT * FROM phase_results WHERE run_id = @runId AND phase = @phase";
        var row = await connection.QueryFirstOrDefaultAsync<dynamic>(sql, new { runId, phase = (int)phase });

        if (row == null) return null;

        return new PhaseResult(
            Success: row.success == 1,
            OutputPath: row.output_path,
            ErrorMessage: row.error_message,
            Duration: TimeSpan.FromTicks((long)row.duration_ticks),
            Artifacts: JsonSerializer.Deserialize<Dictionary<string, object>>(row.artifacts, _jsonOptions) ?? new Dictionary<string, object>()
        );
    }

    private Run MapRowToRun(dynamic row)
    {
        return new Run(
            Id: row.id,
            FeatureId: row.feature_id,
            CurrentPhase: (RunPhase)(int)row.current_phase,
            Status: (RunStatus)(int)row.status,
            StartedAt: DateTime.Parse(row.started_at),
            CompletedAt: row.completed_at != null ? DateTime.Parse(row.completed_at) : null,
            SpecPath: row.spec_path,
            PlanPath: row.plan_path,
            ReviewPath: row.review_path,
            VerifyPath: row.verify_path,
            ShipPath: row.ship_path,
            LearnPath: row.learn_path,
            Metadata: JsonSerializer.Deserialize<Dictionary<string, object>>(row.metadata, _jsonOptions) ?? new Dictionary<string, object>(),
            RepoPath: row.repo_path
        );
    }
}