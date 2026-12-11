DROP MATERIALIZED VIEW dw.theme_shift;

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
),
eligible AS (
    SELECT w.*
    FROM windows w
    CROSS JOIN dw.strength_config cfg
    WHERE w.earlier_judged >= cfg.min_judged_for_shift
      AND w.recent_judged >= cfg.min_judged_for_shift
),
rated AS (
    SELECT
        e.*,
        e.recent_upheld::numeric / nullif(e.recent_judged, 0) - e.earlier_upheld::numeric / nullif(e.earlier_judged, 0) AS difference,
        (e.earlier_upheld + e.recent_upheld)::numeric / nullif(e.earlier_judged + e.recent_judged, 0) AS pooled_rate
    FROM eligible e
),
tested AS (
    SELECT
        r.*,
        CASE
            WHEN r.pooled_rate IS NULL OR r.pooled_rate IN (0, 1) OR r.earlier_judged = 0 OR r.recent_judged = 0 THEN NULL
            ELSE erfc(
                abs(r.difference)
                / sqrt(r.pooled_rate * (1 - r.pooled_rate) * (1.0 / nullif(r.earlier_judged, 0) + 1.0 / nullif(r.recent_judged, 0)))
                / sqrt(2::numeric)
            )::numeric
        END AS p
    FROM rated r
)
SELECT
    t.theme_sk,
    t.earlier_upheld,
    t.earlier_judged,
    round(t.earlier_upheld::numeric / nullif(t.earlier_judged, 0), 3) AS earlier_rate,
    t.recent_upheld,
    t.recent_judged,
    round(t.recent_upheld::numeric / nullif(t.recent_judged, 0), 3) AS recent_rate,
    round(t.difference, 3) AS rate_difference,
    round(t.p, 4) AS p_value
FROM tested t
CROSS JOIN dw.strength_config cfg
WHERE t.p < cfg.shift_max_p_value
  AND abs(t.difference) >= cfg.shift_min_points / 100.0
WITH NO DATA;

CREATE UNIQUE INDEX idx_theme_shift_pk ON dw.theme_shift (theme_sk);
