-- 試合 DB スキーマ版 3（データ設計書 §3.1 ENT-10・ENT-11）。試合とショートのお気に入り（FN-30）。
-- 既存の行は 0（お気に入りでない）。

ALTER TABLE matches ADD COLUMN favorite INTEGER NOT NULL DEFAULT 0 CHECK (favorite IN (0, 1));
ALTER TABLE shorts ADD COLUMN favorite INTEGER NOT NULL DEFAULT 0 CHECK (favorite IN (0, 1));
