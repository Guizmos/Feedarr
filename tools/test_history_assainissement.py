from contextlib import closing
import importlib.util
from pathlib import Path
import sqlite3
import tempfile
import unittest
from unittest.mock import patch

SPEC = importlib.util.spec_from_file_location("history", Path(__file__).with_name("history-assainissement.py"))
history = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(history)
MIGRATIONS = Path(__file__).resolve().parents[1] / "src/Feedarr.Api/Data/Migrations"


class Fixture(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.source, self.archive, self.rehearsal, self.output = (
            self.root / name for name in ("source", "archive", "rehearsal", "output"))
        (self.source / "posters").mkdir(parents=True)
        with closing(sqlite3.connect(self.source / history.DB)) as connection:
            for path in sorted(MIGRATIONS.glob("*.sql")):
                # This idempotent ALTER is handled by C# and already included in the fixture schema.
                if not path.name.startswith("0047"):
                    connection.executescript(path.read_text())
                connection.execute("INSERT INTO schema_migrations VALUES (?,1)", (path.name,))
            connection.executescript("""
                INSERT INTO sources(id,name,torznab_url,api_key,enabled,created_at_ts,updated_at_ts)
                VALUES(1,'disabled','https://example.invalid','',0,1,1);
                INSERT INTO media_entities(id,title_clean,unified_category,retention_origin,poster_file,created_at_ts,updated_at_ts)
                VALUES
                (1,'legacy','Film','legacy_unknown','tmdb-1-w500.jpg',1,1),
                (2,'linked','Film','legacy_unknown','tmdb-2-w500.jpg',1,1),
                (3,'manual','Film','legacy_unknown','tmdb-3-w500.jpg',1,1),
                (4,'arr','Film','legacy_unknown',NULL,1,1),
                (5,'proof','Film','legacy_unknown',NULL,1,1),
                (6,'donor','Film','legacy_unknown',NULL,1,1),
                (7,'other owner','Film','legacy_unknown','tmdb-7-w500.jpg',1,1),
                (8,'ambiguous arr','Film','legacy_unknown',NULL,1,1),
                (9,'request','Film','legacy_unknown',NULL,1,1),
                (10,'manual key','Film','legacy_unknown',NULL,1,1),
                (11,'unknown field','Film','legacy_unknown',NULL,1,1);
                INSERT INTO releases(id,source_id,entity_id,guid,title,title_clean,created_at_ts)
                VALUES(1,1,2,'guid','linked','linked',1);
                INSERT INTO media_entity_arr_status(entity_id,in_sonarr,checked_at_ts,match_method)
                VALUES(4,1,1,'id'),(8,0,1,NULL);
                INSERT INTO local_identity_reuse VALUES (1,2,1,6,'tmdb','42','fixture',1);
                UPDATE media_entities SET ext_snapshot_version=1 WHERE id=5;
                UPDATE media_entities SET request_tmdb_id=42 WHERE id=9;
                ALTER TABLE media_entities ADD COLUMN future_data TEXT;
                UPDATE media_entities SET future_data='keep' WHERE id=11;
                INSERT INTO poster_matches(fingerprint,normalized_title,poster_file,match_source,created_ts,last_seen_ts)
                VALUES
                ('retire','legacy','tmdb-1-w500.jpg','tmdb',1,1),
                ('protected','linked','tmdb-2-w500.jpg','tmdb',1,1),
                ('manual','manual','tmdb-3-w500.jpg','manual',1,1),
                ('key','manual key',NULL,'manual',1,1),
                ('other','other owner','tmdb-7-w500.jpg','tmdb',1,1),
                ('unassociated','unknown','tmdb-8-w500.jpg','tmdb',1,1);
                CREATE TABLE custom_owner(poster_file TEXT);
                INSERT INTO custom_owner VALUES('TMDB-7-W500.JPG');
            """)
        for name in ("tmdb-1-w500.jpg", "tmdb-2-w500.jpg", "tmdb-3-w500.jpg", "tmdb-7-w500.jpg"):
            (self.source / "posters" / name).write_bytes(b"fixture-image")

    def package(self):
        report = history.plan(self.source)[0]
        history.archive_data(self.source, self.archive, self.rehearsal, report["plan_id"])
        return report

    def test_joint_plan_and_verified_restore(self):
        before = history.manifest(self.source)
        report, selections, _ = history.plan(self.source)
        self.assertEqual(history.manifest(self.source), before)
        self.assertEqual(selections, {history.ENTITY: {1, 7}, history.CACHE: {"retire"}})
        self.assertEqual(report["potential_logical_bytes"]["flat_bytes"], len(b"fixture-image"))
        self.assertEqual(report["reasons"][history.ENTITY]["matching_proof"], 2)
        self.assertEqual(report["reasons"][history.ENTITY]["arr_status"], 2)
        self.package()
        with self.assertRaisesRegex(ValueError, "acceptance"):
            history.apply(self.archive, self.rehearsal, self.output, report["plan_id"], "")
        self.assertFalse(self.output.exists())
        result = history.apply(self.archive, self.rehearsal, self.output, report["plan_id"], history.ACCEPT)
        self.assertEqual(result["actual_after"], {history.ENTITY: 9, history.CACHE: 5})
        self.assertEqual(result["physical_deletions"], 0)
        self.assertEqual(history.manifest(self.source), before)
        package, _, _ = history.verify_archive(self.archive)
        rollback = self.root / "rollback"
        history.copy_verified(self.archive / "data", rollback, package["files"])
        self.assertEqual(history.manifest(rollback), before)

    def test_refuse_incomplete_rehearsal_and_corrupt_archive(self):
        report = self.package()
        filename = "posters/tmdb-1-w500.jpg"
        (self.rehearsal / filename).unlink()
        with self.assertRaisesRegex(ValueError, "rollback rehearsal"):
            history.apply(self.archive, self.rehearsal, self.output, report["plan_id"], history.ACCEPT)
        (self.archive / "data" / filename).write_bytes(b"corrupt")
        with self.assertRaisesRegex(ValueError, "corrupt archive"):
            history.apply(self.archive, self.rehearsal, self.output, report["plan_id"], history.ACCEPT)
        self.assertFalse(self.output.exists())

    def test_resume_after_committed_entity_batch_and_revalidate(self):
        report = self.package()
        original_connect = history.connect

        class Interrupted(sqlite3.Connection):
            def commit(self):
                super().commit()
                raise InterruptedError("after commit")

        def interrupt(root, writable=False):
            if not writable:
                return original_connect(root)
            connection = sqlite3.connect(root / history.DB, factory=Interrupted, isolation_level=None)
            connection.row_factory = sqlite3.Row
            return connection

        with patch.object(history, "connect", interrupt), self.assertRaises(InterruptedError):
            history.apply(self.archive, self.rehearsal, self.output, report["plan_id"], history.ACCEPT)
        self.assertEqual(history.apply(self.archive, self.rehearsal, self.output, report["plan_id"],
                                       history.ACCEPT)["actual_after"], {history.ENTITY: 9, history.CACHE: 5})
        self.assertEqual(history.apply(self.archive, self.rehearsal, self.output, report["plan_id"],
                                       history.ACCEPT)["retired"], {history.ENTITY: 2, history.CACHE: 1})

    def test_refuse_existing_output_without_rehearsal_marker(self):
        report = self.package()
        document, _, _ = history.verify_archive(self.archive)
        history.copy_verified(self.source, self.output, document["files"])
        with self.assertRaisesRegex(ValueError, "created from this archive"):
            history.apply(self.archive, self.rehearsal, self.output, report["plan_id"], history.ACCEPT)
        self.assertEqual(history.manifest(self.output), document["files"])

    def test_resume_refuses_new_owner(self):
        report = self.package()
        original_classify = history.classify

        def interrupt_after_classification(connection, historical_files=None):
            classified = original_classify(connection, historical_files)
            if historical_files is not None:
                # No work has committed yet. Another connection cannot publish while
                # the classification transaction owns the SQLite writer reservation.
                other = sqlite3.connect(self.output / history.DB, timeout=0)
                with closing(other), self.assertRaisesRegex(sqlite3.OperationalError, "locked"):
                    other.execute("INSERT INTO custom_owner VALUES('tmdb-1-w500.jpg')")
                raise InterruptedError("before first batch")
            return classified

        with patch.object(history, "classify", interrupt_after_classification), self.assertRaises(InterruptedError):
            history.apply(self.archive, self.rehearsal, self.output, report["plan_id"], history.ACCEPT)
        with closing(sqlite3.connect(self.output / history.DB)) as connection:
            connection.execute("INSERT INTO custom_owner VALUES('tmdb-1-w500.jpg')")
            connection.commit()
        with self.assertRaisesRegex(ValueError, "dependency changed"):
            history.apply(self.archive, self.rehearsal, self.output, report["plan_id"], history.ACCEPT)


if __name__ == "__main__":
    unittest.main()
