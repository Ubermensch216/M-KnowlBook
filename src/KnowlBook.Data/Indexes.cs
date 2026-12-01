using System.Runtime.InteropServices;
using KnowlBook.Core;

namespace KnowlBook.Data;

/// <summary>Embedding vectors (rebuildable, so not in the change log). Kept in memory for whole-library comparison (D3: no vector DB).</summary>
public sealed class EmbeddingStore(Db db)
{
    public bool Fresh(string entity, string id, string aspect, string model, string hash) =>
        db.Scalar("SELECT 1 FROM embeddings WHERE entity=$0 AND entity_id=$1 AND aspect=$2 AND model=$3 AND content_hash=$4", entity, id, aspect, model, hash) is not null;

    public void Save(string entity, string id, string aspect, string model, float[] vec, string hash) =>
        db.Exec("""
            INSERT INTO embeddings(entity,entity_id,aspect,model,dim,vec,content_hash) VALUES($0,$1,$2,$3,$4,$5,$6)
            ON CONFLICT(entity,entity_id,aspect,model) DO UPDATE SET dim=excluded.dim, vec=excluded.vec, content_hash=excluded.content_hash
            """, entity, id, aspect, model, vec.Length, MemoryMarshal.AsBytes(vec.AsSpan()).ToArray(), hash);

    public void Remove(string entity, string id, string aspect) => db.Exec("DELETE FROM embeddings WHERE entity=$0 AND entity_id=$1 AND aspect=$2", entity, id, aspect);

    public Dictionary<(string Id, string Aspect), float[]> Load(string entity, string model)
    {
        var map = new Dictionary<(string, string), float[]>();
        foreach (var r in db.Rows("SELECT entity_id, aspect, vec FROM embeddings WHERE entity=$0 AND model=$1", entity, model))
            map[((string)r["entity_id"]!, (string)r["aspect"]!)] = MemoryMarshal.Cast<byte, float>((byte[])r["vec"]!).ToArray();
        return map;
    }

    public int Count(string model) => Convert.ToInt32(db.Scalar("SELECT COUNT(*) FROM embeddings WHERE model=$0", model));
}

/// <summary>The background queue (구현 계획 4.6). Survives restarts; the same text, model and prompt version is never computed twice.</summary>
public sealed class JobQueue(Db db)
{
    public sealed record Job(string Id, string Purpose, string EntityId, int Attempts);

    public void Enqueue(string purpose, string entityId)
    {
        if (db.Scalar("SELECT 1 FROM ai_jobs WHERE purpose=$0 AND entity_id=$1 AND state='pending'", purpose, entityId) is not null) return;
        db.Exec("INSERT INTO ai_jobs(id,purpose,entity_id,state,attempts,created_at) VALUES($0,$1,$2,'pending',0,$3)", Ids.New(), purpose, entityId, db.NowText);
    }

    public Job? Next() => db.Rows("SELECT * FROM ai_jobs WHERE state='pending' ORDER BY created_at LIMIT 1")
        .Select(r => new Job((string)r["id"]!, (string)r["purpose"]!, (string)r["entity_id"]!, Convert.ToInt32(r["attempts"]))).FirstOrDefault();

    public void Done(string id, string model, long ms) => db.Exec("UPDATE ai_jobs SET state='done', model=$1, elapsed_ms=$2 WHERE id=$0", id, model, ms);

    /// <summary>A failure is retried once later, then given up (구현 계획 4.4: parse failure → one retry, then dropped).</summary>
    public void Fail(string id, string error) =>
        db.Exec("UPDATE ai_jobs SET attempts=attempts+1, error=$1, state=CASE WHEN attempts+1 >= 2 THEN 'failed' ELSE 'pending' END WHERE id=$0", id, error);

    public int Pending => Convert.ToInt32(db.Scalar("SELECT COUNT(*) FROM ai_jobs WHERE state='pending'"));

    public void ClearFinished() => db.Exec("DELETE FROM ai_jobs WHERE state IN ('done','failed')");
}

/// <summary>Stored structure comparisons for game step ②: valid only while both cards' texts are unchanged.</summary>
public sealed class JudgmentStore(Db db)
{
    public sealed record Judgment(string StructureA, string StructureB, string Difference, int Score);

    public Judgment? Get(string a, string b, string aHash, string bHash, string model, string version) =>
        db.Rows("SELECT * FROM pair_judgments WHERE a_id=$0 AND b_id=$1 AND a_hash=$2 AND b_hash=$3 AND model=$4 AND prompt_version=$5", a, b, aHash, bHash, model, version)
          .Select(r => new Judgment((string)r["structure_a"]!, (string)r["structure_b"]!, (string)r["difference"]!, Convert.ToInt32(r["score"]))).FirstOrDefault();

    public void Save(string a, string b, string aHash, string bHash, string model, string version, Judgment j) =>
        db.Exec("""
            INSERT INTO pair_judgments VALUES($0,$1,$2,$3,$4,$5,$6,$7,$8,$9,$10)
            ON CONFLICT(a_id,b_id,model,prompt_version) DO UPDATE SET a_hash=excluded.a_hash, b_hash=excluded.b_hash, score=excluded.score,
              structure_a=excluded.structure_a, structure_b=excluded.structure_b, difference=excluded.difference, judged_at=excluded.judged_at
            """, a, b, aHash, bHash, model, version, j.Score, j.StructureA, j.StructureB, j.Difference, db.NowText);
}
