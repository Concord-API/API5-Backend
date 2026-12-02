CREATE MATERIALIZED VIEW dw.theme_shift AS
WITH windows AS (
    SELECT
        theme_sk,
        sum(claim_upheld_count) FILTER (WHERE year BETWEEN 2021 AND 2024)::bigint AS earlier_upheld,
        sum(claim_upheld_count + claim_rejected_count) FILTER (WHERE year BETWEEN 2021 AND 2024)::bigint AS earlier_judged,
        sum(claim_upheld_count) FILTER (WHERE year BETWEEN 2025 AND 2026)::bigint AS recent_upheld,
        sum(claim_upheld_count + claim_rejected_count) FILTER (WHERE year BETWEEN 2025 AND 2026)::bigint AS recent_judged
    FROM dw.theme_by_year
    GROUP BY theme_sk
)
SELECT
    theme_sk,
    earlier_upheld,
    earlier_judged,
    round(earlier_upheld::numeric / earlier_judged, 3) AS earlier_rate,
    recent_upheld,
    recent_judged,
    round(recent_upheld::numeric / recent_judged, 3) AS recent_rate
FROM windows
WHERE earlier_judged > 0
  AND recent_judged > 0
WITH NO DATA;

CREATE UNIQUE INDEX idx_theme_shift_pk ON dw.theme_shift (theme_sk);
