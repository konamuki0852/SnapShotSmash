-- 試合 DB スキーマ版 1（データ設計書 §3.1 ENT-09〜12）。日時はローカル時刻の ISO 8601（yyyy-MM-ddTHH:mm:ss）。

-- ENT-09 録画
CREATE TABLE recordings (
    id                 INTEGER PRIMARY KEY AUTOINCREMENT,
    path               TEXT UNIQUE,
    name               TEXT NOT NULL,
    recorded_at        TEXT NOT NULL,
    recorded_at_source TEXT NOT NULL
        CHECK (recorded_at_source IN ('creation_time', 'last_write_time', 'file_name', 'clip_file_time')),
    duration_sec       REAL,
    size_bytes         INTEGER,
    file_mtime         TEXT,
    created_at         TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%S', 'now', 'localtime'))
);

-- ENT-10 試合
CREATE TABLE matches (
    id               INTEGER PRIMARY KEY AUTOINCREMENT,
    recording_id     INTEGER NOT NULL REFERENCES recordings (id) ON DELETE CASCADE,
    match_no         INTEGER NOT NULL CHECK (match_no >= 1),
    start_sec        REAL,
    end_sec          REAL,
    duration_sec     REAL,
    played_at        TEXT NOT NULL,
    clip_path        TEXT NOT NULL UNIQUE,
    thumb_path       TEXT,
    outcome          TEXT CHECK (outcome IN ('win', 'lose', 'unknown')),
    outcome_source   TEXT CHECK (outcome_source IN ('auto', 'manual', 'file_name')),
    gsp              INTEGER CHECK (gsp BETWEEN 1000000 AND 99999999),
    gsp_source       TEXT CHECK (gsp_source IN ('auto', 'manual', 'file_name')),
    my_fighter       TEXT,
    opponent_fighter TEXT,
    fighter_source   TEXT CHECK (fighter_source IN ('auto', 'manual')),
    shorted          INTEGER NOT NULL DEFAULT 0 CHECK (shorted IN (0, 1)),
    created_at       TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%S', 'now', 'localtime')),
    updated_at       TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%S', 'now', 'localtime')),
    -- 録画内の番号は一意（この UNIQUE の索引が recording_id による検索も兼ねる）
    UNIQUE (recording_id, match_no),
    CHECK (start_sec IS NULL OR end_sec IS NULL OR end_sec > start_sec)
);

-- 絞り込み・統計を 1 万件で 1 秒以内にするための索引（NFR-11）
CREATE INDEX idx_matches_played_at ON matches (played_at);
CREATE INDEX idx_matches_opponent ON matches (opponent_fighter, played_at);
CREATE INDEX idx_matches_outcome ON matches (outcome, played_at);

-- ENT-11 ショート（編集パラメータは持たない）
CREATE TABLE shorts (
    id          INTEGER PRIMARY KEY AUTOINCREMENT,
    match_id    INTEGER REFERENCES matches (id) ON DELETE SET NULL,
    path        TEXT NOT NULL UNIQUE,
    thumb_path  TEXT,
    uploaded    INTEGER NOT NULL DEFAULT 0 CHECK (uploaded IN (0, 1)),
    uploaded_at TEXT,
    video_url   TEXT,
    created_at  TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%S', 'now', 'localtime'))
);

CREATE INDEX idx_shorts_match ON shorts (match_id);

-- ENT-12 アプリ管理情報（v1.x 取り込みの完了印など。DB を作り直すと消える）
CREATE TABLE app_meta (
    key   TEXT PRIMARY KEY,
    value TEXT NOT NULL
);
