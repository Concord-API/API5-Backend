ALTER TABLE dw.strength_config
    ADD COLUMN min_judged_for_precedent_split smallint NOT NULL DEFAULT 20
        CHECK (min_judged_for_precedent_split > 0);

CREATE MATERIALIZED VIEW dw.theme_precedent_split AS
WITH sides AS (
    SELECT
        r.theme_sk,
        r.precedent_sk,
        p.judged_at,
        r.link_method,
        r.similarity,
        r.similarity_threshold,
        coalesce(sum(y.claim_upheld_count) FILTER (WHERE y.year < date_part('year', p.judged_at)), 0)::bigint AS before_upheld,
        coalesce(sum(y.claim_upheld_count + y.claim_rejected_count) FILTER (WHERE y.year < date_part('year', p.judged_at)), 0)::bigint AS before_judged,
        coalesce(sum(y.claim_upheld_count) FILTER (WHERE y.year > date_part('year', p.judged_at)), 0)::bigint AS after_upheld,
        coalesce(sum(y.claim_upheld_count + y.claim_rejected_count) FILTER (WHERE y.year > date_part('year', p.judged_at)), 0)::bigint AS after_judged
    FROM dw.theme_related_repetitive r
    JOIN dw.dim_precedent p ON p.precedent_sk = r.precedent_sk
    LEFT JOIN dw.theme_by_year y ON y.theme_sk = r.theme_sk
    GROUP BY r.theme_sk, r.precedent_sk, p.judged_at, r.link_method, r.similarity, r.similarity_threshold
)
SELECT
    s.theme_sk,
    s.precedent_sk,
    s.judged_at,
    s.before_upheld,
    s.before_judged,
    CASE WHEN s.before_judged >= cfg.min_judged_for_precedent_split
        THEN round(s.before_upheld::numeric / nullif(s.before_judged, 0), 3)
    END AS before_rate,
    s.after_upheld,
    s.after_judged,
    CASE WHEN s.after_judged >= cfg.min_judged_for_precedent_split
        THEN round(s.after_upheld::numeric / nullif(s.after_judged, 0), 3)
    END AS after_rate,
    s.link_method,
    s.similarity,
    s.similarity_threshold
FROM sides s
CROSS JOIN dw.strength_config cfg
WITH NO DATA;

CREATE UNIQUE INDEX idx_theme_precedent_split_pk ON dw.theme_precedent_split (theme_sk);
