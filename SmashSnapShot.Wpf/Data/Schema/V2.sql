-- 試合 DB スキーマ版 2（データ設計書 §3.1 ENT-10）。総合世界戦闘力と、自分キャラごとの世界戦闘力を引く索引を足す。
-- 版 1 から移した試合の total_gsp は NULL（読めない/未判定と同じ扱い）。

ALTER TABLE matches ADD COLUMN total_gsp INTEGER CHECK (total_gsp BETWEEN 1000000 AND 99999999);

-- キャラごとの世界戦闘力の推移・直近値（NFR-11）
CREATE INDEX idx_matches_my_fighter ON matches (my_fighter, played_at);
