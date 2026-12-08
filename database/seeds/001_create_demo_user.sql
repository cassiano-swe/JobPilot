-- Isolated development only. The demonstration password is publicly known.
BEGIN;

INSERT INTO users (id, name, email, password_hash, active)
VALUES ('4a23620c-6994-4d67-80cc-9b347568f585', 'Demo User', 'demo@superapp.example',
        'AQAAAAIAAYagAAAAEEskfeUphfYDm5qfrCc+eUjcbTpSRx2RGaw88ZQuBRHoopgtgYzjga7eqmc3Twr6yA==', TRUE)
ON CONFLICT (email) DO NOTHING;

COMMIT;
