ALTER TABLE dw.strength_config
    ADD COLUMN related_precedent_min_similarity real NOT NULL DEFAULT 0.60
        CHECK (related_precedent_min_similarity BETWEEN 0 AND 1);

CREATE VIEW dw.theme_related_repetitive AS
SELECT DISTINCT ON (btp.theme_sk)
    btp.theme_sk,
    btp.precedent_sk,
    btp.link_method,
    btp.similarity,
    cfg.related_precedent_min_similarity AS similarity_threshold
FROM dw.bridge_theme_precedent btp
JOIN dw.dim_precedent p ON p.precedent_sk = btp.precedent_sk
CROSS JOIN dw.strength_config cfg
WHERE p.precedent_kind = 'Tema'
  AND p.judged_at IS NOT NULL
  AND btp.similarity >= cfg.related_precedent_min_similarity
ORDER BY btp.theme_sk, btp.similarity DESC, p.precedent_number DESC;
