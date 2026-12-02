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
tested AS (
    SELECT
        e.*,
        e.recent_upheld::numeric / e.recent_judged - e.earlier_upheld::numeric / e.earlier_judged AS difference,
        (e.earlier_upheld + e.recent_upheld)::numeric / (e.earlier_judged + e.recent_judged) AS pooled_rate
    FROM eligible e
)
SELECT
    theme_sk,
    earlier_upheld,
    earlier_judged,
    round(earlier_upheld::numeric / earlier_judged, 3) AS earlier_rate,
    recent_upheld,
    recent_judged,
    round(recent_upheld::numeric / recent_judged, 3) AS recent_rate,
    round(difference, 3) AS rate_difference,
    CASE
        WHEN pooled_rate IN (0, 1) THEN NULL
        ELSE round(erfc(
            abs(difference)
            / sqrt(pooled_rate * (1 - pooled_rate) * (1.0 / earlier_judged + 1.0 / recent_judged))
            / sqrt(2::numeric)
        )::numeric, 4)
    END AS p_value
FROM tested
WITH NO DATA;

CREATE UNIQUE INDEX idx_theme_shift_pk ON dw.theme_shift (theme_sk);
