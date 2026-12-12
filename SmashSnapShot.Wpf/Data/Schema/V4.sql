-- 試合 DB スキーマ版 4（データ設計書 §3.1 ENT-13）。分割の記録（FN-31。録画の自動分割で同じ録画を分け直さないため）。
-- recordings と外部キーで結ばない（試合を全部外して recordings が消えても記録は残す）。
-- 版 4 より前に保存した録画は、移行のときに manual として写す。

CREATE TABLE split_log (
    path       TEXT NOT NULL PRIMARY KEY COLLATE NOCASE,
    file_mtime TEXT NOT NULL,
    split_at   TEXT NOT NULL,
    source     TEXT NOT NULL CHECK (source IN ('manual', 'scheduled')),
    matches    INTEGER NOT NULL DEFAULT 0 CHECK (matches >= 0)
);

INSERT OR IGNORE INTO split_log (path, file_mtime, split_at, source, matches)
SELECT r.path, r.file_mtime, strftime('%Y-%m-%dT%H:%M:%S', 'now', 'localtime'), 'manual',
       (SELECT COUNT(*) FROM matches m WHERE m.recording_id = r.id)
FROM recordings r
WHERE r.path IS NOT NULL AND r.file_mtime IS NOT NULL;
