import json
import os
import re
import stat
import tempfile
import unittest
from datetime import UTC, datetime
from pathlib import Path

from sync_github_docs import (
    SyncError,
    is_allowed_document,
    load_configuration,
    prepare_cache_body,
    redact_personal_data,
    scan_for_secrets,
    scan_for_restricted_content,
    synchronize,
    write_json_atomically,
)


class FakeGitHubClient:
    def __init__(self, *, private=False, markdown=b"# FinTrack\n\nPublic project documentation."):
        self.private = private
        self.markdown = markdown
        self.requested_raw_files = []

    def get_json(self, url):
        if url.endswith("/repos/Padokazzz/FinTrack"):
            return {
                "full_name": "Padokazzz/FinTrack",
                "private": self.private,
                "default_branch": "main",
                "language": "C#",
                "license": {"spdx_id": None},
            }
        if url.endswith("/branches/main"):
            return {
                "commit": {
                    "sha": "a" * 40,
                    "commit": {"tree": {"sha": "b" * 40}},
                }
            }
        if url.endswith("/git/trees/bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb?recursive=1"):
            return {
                "truncated": False,
                "tree": [{"path": "README.md", "type": "blob", "mode": "100644", "size": len(self.markdown)}],
            }
        raise AssertionError(f"Unexpected API request: {url}")

    def get_bytes(self, url):
        self.requested_raw_files.append(url)
        return self.markdown


class GitHubDocsSyncTests(unittest.TestCase):
    def setUp(self):
        self.allowlist, self.denylist, self.secret_patterns = load_configuration()
        self.fintrack = next(
            repository for repository in self.allowlist if repository["fullName"] == "Padokazzz/FinTrack"
        )

    def test_allowlist_contains_only_the_explicit_public_repositories(self):
        self.assertEqual(
            {
                "Padokazzz/Portfolio",
                "Padokazzz/elite-dev-leilao-online",
                "Padokazzz/FinTrack",
                "Padokazzz/fintrack-web",
                "Padokazzz/mtg-proxy-printer",
                "Padokazzz/homelab-panel",
                "Padokazzz/minecraft-panel",
                "Padokazzz/banguela-api",
                "Padokazzz/Padokazzz",
            },
            {repository["fullName"] for repository in self.allowlist},
        )

    def test_document_filter_allows_only_readme_and_docs_markdown(self):
        excluded = self.denylist["excludedPathPatterns"]

        self.assertTrue(is_allowed_document("README.md", excluded))
        self.assertTrue(is_allowed_document("docs/architecture/overview.mdx", excluded))
        self.assertFalse(is_allowed_document("src/Program.cs", excluded))
        self.assertFalse(is_allowed_document("docs/.env.md", excluded))
        self.assertFalse(is_allowed_document("docs/generated/schema.md", excluded))
        self.assertFalse(is_allowed_document("../README.md", excluded))

    def test_private_repository_is_rejected_before_fetching_its_files(self):
        client = FakeGitHubClient(private=True)

        with self.assertRaisesRegex(SyncError, "is private"):
            synchronize(client, [self.fintrack], self.denylist, self.secret_patterns)

        self.assertEqual([], client.requested_raw_files)

    def test_secret_in_public_document_stops_the_sync(self):
        client = FakeGitHubClient(markdown=b'## Setup\n\napi_key="ghp_abcdefghijklmnopqrstuvwxyz1234567890"')

        with self.assertRaisesRegex(SyncError, "Potential credential"):
            synchronize(client, [self.fintrack], self.denylist, self.secret_patterns)

    def test_public_document_chunk_carries_commit_pinned_citation_metadata(self):
        client = FakeGitHubClient()
        chunks, manifest = synchronize(
            client,
            [self.fintrack],
            self.denylist,
            self.secret_patterns,
            datetime(2026, 12, 28, tzinfo=UTC),
        )

        self.assertEqual(1, len(chunks))
        chunk = chunks[0]
        self.assertEqual("public-repository", chunk["trust"])
        self.assertEqual("Padokazzz/FinTrack", chunk["repository"])
        self.assertEqual("a" * 40, chunk["commitSha"])
        self.assertIn(f"/blob/{'a' * 40}/README.md", chunk["publicUrl"])
        self.assertIn(chunk["publicUrl"], chunk["answer"])
        self.assertEqual("fintrack", chunk["projectId"])
        self.assertEqual(1, manifest["chunkCount"])

    def test_personal_contact_details_are_redacted_before_chunking(self):
        patterns = [re.compile(pattern, re.IGNORECASE) for pattern in self.denylist["personalDataPatterns"]]

        text, count = redact_personal_data("Contact: leonardo@example.com", patterns)

        self.assertEqual(1, count)
        self.assertNotIn("leonardo@example.com", text)
        self.assertIn("[contact details removed]", text)

    def test_http_cache_redacts_contact_details_and_refuses_secret_content(self):
        personal_patterns = [
            re.compile(pattern, re.IGNORECASE) for pattern in self.denylist["personalDataPatterns"]
        ]
        restricted_patterns = [
            re.compile(pattern, re.IGNORECASE) for pattern in self.denylist["restrictedContentPatterns"]
        ]
        cached = prepare_cache_body(
            "https://raw.githubusercontent.com/Padokazzz/FinTrack/sha/README.md",
            b"Contact leonardo@example.com",
            self.secret_patterns,
            restricted_patterns,
            personal_patterns,
        )
        self.assertIsNotNone(cached)
        self.assertNotIn(b"leonardo@example.com", cached)
        self.assertIn(b"[contact details removed]", cached)

        with self.assertRaisesRegex(SyncError, "Potential credential"):
            prepare_cache_body(
                "https://raw.githubusercontent.com/Padokazzz/FinTrack/sha/README.md",
                b'api_key="ghp_abcdefghijklmnopqrstuvwxyz1234567890"',
                self.secret_patterns,
                restricted_patterns,
                personal_patterns,
            )

    def test_api_cache_keeps_only_repository_metadata_needed_for_sync(self):
        response = json.dumps(
            {
                "full_name": "Padokazzz/FinTrack",
                "private": False,
                "default_branch": "main",
                "language": "C#",
                "license": {"spdx_id": None},
                "owner": {"email": "leonardo@example.com"},
            }
        ).encode()
        cached = prepare_cache_body(
            "https://api.github.com/repos/Padokazzz/FinTrack",
            response,
            self.secret_patterns,
            [],
            [],
        )

        self.assertIsNotNone(cached)
        cached_json = json.loads(cached)
        self.assertEqual("Padokazzz/FinTrack", cached_json["full_name"])
        self.assertNotIn(b"leonardo@example.com", cached)
        self.assertNotIn("owner", cached_json)

    def test_api_tree_cache_keeps_only_safe_document_paths(self):
        response = json.dumps(
            {
                "sha": "a" * 40,
                "truncated": False,
                "tree": [
                    {"path": "README.md", "type": "blob", "mode": "100644", "size": 20},
                    {"path": "src/Program.cs", "type": "blob", "mode": "100644", "size": 20},
                    {"path": "docs/guide.md", "type": "blob", "mode": "100644", "size": 20},
                    {"path": "docs/.env.md", "type": "blob", "mode": "100644", "size": 20},
                    {"path": "docs/contact@example.com.md", "type": "blob", "mode": "100644", "size": 20},
                ],
            }
        ).encode()
        cached = prepare_cache_body(
            "https://api.github.com/repos/Padokazzz/FinTrack/git/trees/sha?recursive=1",
            response,
            self.secret_patterns,
            [re.compile(pattern, re.IGNORECASE) for pattern in self.denylist["restrictedContentPatterns"]],
            [re.compile(pattern, re.IGNORECASE) for pattern in self.denylist["personalDataPatterns"]],
            self.denylist["excludedPathPatterns"],
        )

        self.assertIsNotNone(cached)
        paths = {entry["path"] for entry in json.loads(cached)["tree"]}
        self.assertEqual({"README.md", "docs/guide.md"}, paths)

    def test_secret_scanner_rejects_private_key_material(self):
        patterns = [re.compile(pattern) for pattern in self.denylist["secretPatterns"]]

        with self.assertRaisesRegex(SyncError, "Potential credential"):
            scan_for_secrets(
                "-----BEGIN RSA PRIVATE KEY-----",
                patterns,
                "Padokazzz/FinTrack",
                "README.md",
            )

    def test_chat_only_story_details_are_rejected_from_public_docs(self):
        patterns = [re.compile(pattern, re.IGNORECASE) for pattern in self.denylist["restrictedContentPatterns"]]

        with self.assertRaisesRegex(SyncError, "Chat-only personal content"):
            scan_for_restricted_content(
                "The cat had a knife cut.",
                patterns,
                "Padokazzz/Portfolio",
                "README.md",
            )

    def test_versioned_corpus_contains_no_email_shaped_values(self):
        corpus_path = Path(__file__).resolve().parents[1] / "knowledge" / "github" / "github-docs.json"
        corpus = json.loads(corpus_path.read_text(encoding="utf-8"))
        email_pattern = re.compile(r"(?i)\b[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}\b")

        self.assertFalse(any(email_pattern.search(chunk["content"]) for chunk in corpus))

    def test_generated_json_is_readable_by_non_owner_under_restrictive_umask(self):
        with tempfile.TemporaryDirectory() as directory:
            output_path = Path(directory) / "generated.json"
            previous_umask = os.umask(0o077)
            try:
                write_json_atomically(output_path, {"public": True})
            finally:
                os.umask(previous_umask)

            self.assertEqual(0o644, stat.S_IMODE(output_path.stat().st_mode))


if __name__ == "__main__":
    unittest.main()
