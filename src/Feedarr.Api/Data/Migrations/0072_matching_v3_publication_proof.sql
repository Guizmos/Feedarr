-- Release-owned V3 admission provenance. Existing V2 publications have no proof.
ALTER TABLE releases ADD COLUMN matching_v3_proof TEXT;
