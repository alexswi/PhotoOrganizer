-- Issue #9: the review opens on the Photo where the photographer last left the Session.
-- Kept as a Photo id, not a position, so Photos joining the Session later do not move it.
-- Null for a Session never reviewed, which then opens on its first Photo. (Decisions need no change:
-- photos.state has held them since 0002.)

ALTER TABLE sessions ADD COLUMN review_photo_id INTEGER NULL REFERENCES photos(id);
