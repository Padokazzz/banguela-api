#!/usr/bin/env python3
"""Synchronize README and docs from the explicit public GitHub allowlist."""

from __future__ import annotations

import argparse
import base64
import fnmatch
import hashlib
import json
import re
import subprocess
import tempfile
from datetime import UTC, date, datetime
from pathlib import Path, PurePosixPath
from urllib.parse import quote, urlsplit


ROOT = Path(__file__).resolve().parents[1]
ALLOWLIST_PATH = ROOT / "knowledge" / "github" / "allowlist.json"
DENYLIST_PATH = ROOT / "knowledge" / "github" / "denylist.json"
DEFAULT_OUTPUT = ROOT / "knowledge" / "github" / "github-docs.json"
DEFAULT_MANIFEST = ROOT / "knowledge" / "github" / "sync-manifest.json"
API_ROOT = "https://api.github.com"
RAW_ROOT = "https://raw.githubusercontent.com"
CACHE_VERSION = "v2"
MAX_CHUNK_CHARS = 700


class SyncError(RuntimeError):
    """Raised when a source cannot be safely synchronized."""


class GitHubClient:
    def __init__(
        self,
        cache_dir: Path,
        secret_patterns: list[re.Pattern[str]],
        restricted_patterns: list[re.Pattern[str]],
        personal_data_patterns: list[re.Pattern[str]],
        excluded_path_patterns: list[str],
        offline: bool = False,
    ) -> None:
        self.cache_dir = cache_dir
        self.secret_patterns = secret_patterns
        self.restricted_patterns = restricted_patterns
        self.personal_data_patterns = personal_data_patterns
        self.excluded_path_patterns = excluded_path_patterns
        self.offline = offline

    @staticmethod
    def save_cache(path: Path, etag: str, body: bytes) -> None:
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(
            json.dumps(
                {"etag": etag, "body": base64.b64encode(body).decode("ascii")},
                separators=(",", ":"),
            ),
            encoding="utf-8",
        )

    def get_bytes(self, url: str) -> bytes:
        cache_key = f"{CACHE_VERSION}:{url}"
        cache_path = self.cache_dir / f"{hashlib.sha256(cache_key.encode()).hexdigest()}.json"
        cached: dict[str, str] | None = None
        if cache_path.is_file():
            cached = json.loads(cache_path.read_text(encoding="utf-8"))
        if self.offline:
            if cached is None:
                raise SyncError(f"No cached response is available for {url}.")
            body = base64.b64decode(cached["body"])
            cache_body = prepare_cache_body(
                url,
                body,
                self.secret_patterns,
                self.restricted_patterns,
                self.personal_data_patterns,
                self.excluded_path_patterns,
            )
            if cache_body is not None:
                self.save_cache(cache_path, cached.get("etag", ""), cache_body)
                return cache_body
            return body

        request_headers = [
            "--header",
            "User-Agent: banguela-api-public-docs-sync",
            "--header",
            "Accept: application/vnd.github+json" if url.startswith(API_ROOT) else "text/plain",
        ]
        if cached and cached.get("etag"):
            request_headers.extend(["--header", f"If-None-Match: {cached['etag']}"])

        with tempfile.TemporaryDirectory(prefix="banguela-github-sync-") as directory:
            response_path = Path(directory) / "response"
            headers_path = Path(directory) / "headers"
            try:
                result = subprocess.run(
                    [
                        "curl",
                        "--silent",
                        "--show-error",
                        "--location",
                        "--max-time",
                        "20",
                        "--dump-header",
                        str(headers_path),
                        "--output",
                        str(response_path),
                        "--write-out",
                        "%{http_code}",
                        *request_headers,
                        url,
                    ],
                    check=False,
                    capture_output=True,
                    text=True,
                )
            except FileNotFoundError as error:
                raise SyncError("curl is required to fetch public GitHub documentation.") from error
            if result.returncode != 0:
                raise SyncError(f"Could not fetch {url}: {result.stderr.strip()}")
            status = result.stdout.strip()
            if status == "304" and cached is not None:
                body = base64.b64decode(cached["body"])
                cache_body = prepare_cache_body(
                    url,
                    body,
                    self.secret_patterns,
                    self.restricted_patterns,
                    self.personal_data_patterns,
                    self.excluded_path_patterns,
                )
                if cache_body is not None:
                    self.save_cache(cache_path, cached.get("etag", ""), cache_body)
                    return cache_body
                return body
            if status != "200":
                if status == "403" and cached is not None:
                    body = base64.b64decode(cached["body"])
                    cache_body = prepare_cache_body(
                        url,
                        body,
                        self.secret_patterns,
                        self.restricted_patterns,
                        self.personal_data_patterns,
                        self.excluded_path_patterns,
                    )
                    if cache_body is not None:
                        self.save_cache(cache_path, cached.get("etag", ""), cache_body)
                        return cache_body
                raise SyncError(f"GitHub returned HTTP {status} for {url}.")
            body = response_path.read_bytes()
            etag = ""
            if headers_path.is_file():
                for line in headers_path.read_text(encoding="iso-8859-1").splitlines():
                    if line.lower().startswith("etag:"):
                        etag = line.partition(":")[2].strip()

        cache_body = prepare_cache_body(
            url,
            body,
            self.secret_patterns,
            self.restricted_patterns,
            self.personal_data_patterns,
            self.excluded_path_patterns,
        )
        if cache_body is not None:
            self.save_cache(cache_path, etag, cache_body)
        return body

    def get_json(self, url: str) -> dict | list:
        try:
            return json.loads(self.get_bytes(url))
        except json.JSONDecodeError as error:
            raise SyncError(f"GitHub returned invalid JSON for {url}.") from error


def load_configuration() -> tuple[list[dict], dict, list[re.Pattern[str]]]:
    allowlist = json.loads(ALLOWLIST_PATH.read_text(encoding="utf-8"))
    denylist = json.loads(DENYLIST_PATH.read_text(encoding="utf-8"))
    names = [entry["fullName"] for entry in allowlist]
    if len(names) != len(set(names)):
        raise SyncError("The GitHub allowlist contains duplicate repositories.")
    if any(not re.fullmatch(r"Padokazzz/[A-Za-z0-9_.-]+", name) for name in names):
        raise SyncError("Every allowlisted repository must belong to Padokazzz.")
    if any(
        entry.get("visibility") not in (None, "public") or entry.get("private") is True
        for entry in allowlist
    ):
        raise SyncError("Private repositories are forbidden in the GitHub allowlist.")
    secret_patterns = [re.compile(pattern) for pattern in denylist["secretPatterns"]]
    return allowlist, denylist, secret_patterns


def is_allowed_document(path: str, excluded_patterns: list[str]) -> bool:
    normalized = str(PurePosixPath(path))
    if normalized.startswith("/") or ".." in PurePosixPath(normalized).parts:
        return False
    parts = PurePosixPath(normalized).parts
    is_readme = len(parts) == 1 and parts[0].lower() == "readme.md"
    is_docs_markdown = (
        len(parts) >= 2
        and parts[0].lower() == "docs"
        and PurePosixPath(normalized).suffix.lower() in {".md", ".mdx"}
    )
    if not (is_readme or is_docs_markdown):
        return False
    return not any(
        fnmatch.fnmatchcase(normalized, pattern)
        or fnmatch.fnmatchcase(f"/{normalized}", pattern)
        for pattern in excluded_patterns
    )


def scan_for_secrets(text: str, patterns: list[re.Pattern[str]], repository: str, path: str) -> None:
    if any(pattern.search(text) for pattern in patterns):
        raise SyncError(f"Potential credential detected in {repository}/{path}; source was not indexed.")


def scan_for_restricted_content(
    text: str,
    patterns: list[re.Pattern[str]],
    repository: str,
    path: str,
) -> None:
    if any(pattern.search(text) for pattern in patterns):
        raise SyncError(f"Chat-only personal content detected in {repository}/{path}; source was not indexed.")


def redact_personal_data(text: str, patterns: list[re.Pattern[str]]) -> tuple[str, int]:
    redacted_count = 0
    for pattern in patterns:
        text, replacements = pattern.subn("[contact details removed]", text)
        redacted_count += replacements
    return text, redacted_count


def prepare_cache_body(
    url: str,
    body: bytes,
    secret_patterns: list[re.Pattern[str]],
    restricted_patterns: list[re.Pattern[str]],
    personal_data_patterns: list[re.Pattern[str]],
    excluded_path_patterns: list[str] | None = None,
) -> bytes | None:
    if url.startswith(f"{API_ROOT}/"):
        try:
            response = json.loads(body)
        except json.JSONDecodeError:
            return None
        if not isinstance(response, dict):
            return None
        path_parts = urlsplit(url).path.strip("/").split("/")
        if len(path_parts) == 3 and path_parts[0] == "repos":
            license_data = response.get("license") or {}
            if not isinstance(license_data, dict):
                license_data = {}
            sanitized = {
                "full_name": response.get("full_name"),
                "private": response.get("private"),
                "default_branch": response.get("default_branch"),
                "language": response.get("language"),
                "license": {"spdx_id": license_data.get("spdx_id")},
            }
        elif len(path_parts) == 5 and path_parts[0] == "repos" and path_parts[3] == "branches":
            commit = response.get("commit", {})
            if not isinstance(commit, dict):
                return None
            commit_data = commit.get("commit", {})
            if not isinstance(commit_data, dict):
                return None
            tree = commit_data.get("tree", {})
            if not isinstance(tree, dict):
                return None
            sanitized = {
                "commit": {
                    "sha": commit.get("sha"),
                    "commit": {"tree": {"sha": tree.get("sha")}},
                }
            }
        elif (
            len(path_parts) == 6
            and path_parts[0] == "repos"
            and path_parts[3:5] == ["git", "trees"]
        ):
            tree_items = response.get("tree", [])
            if not isinstance(tree_items, list):
                return None
            safe_paths = []
            for item in tree_items:
                if not isinstance(item, dict):
                    continue
                path = item.get("path")
                if not isinstance(path, str) or item.get("mode") == "120000":
                    continue
                if not is_allowed_document(path, excluded_path_patterns or []):
                    continue
                if any(
                    pattern.search(path)
                    for pattern in secret_patterns + restricted_patterns + personal_data_patterns
                ):
                    continue
                safe_paths.append(
                    {
                        key: item[key]
                        for key in ("path", "type", "mode", "size")
                        if key in item
                    }
                )
            sanitized = {
                "sha": response.get("sha"),
                "truncated": response.get("truncated"),
                "tree": safe_paths,
            }
        else:
            return None
        return json.dumps(sanitized, separators=(",", ":")).encode("utf-8")
    if not url.startswith(f"{RAW_ROOT}/"):
        return body
    try:
        text = body.decode("utf-8")
    except UnicodeDecodeError:
        return None

    scan_for_secrets(text, secret_patterns, "public repository", "Markdown document")
    scan_for_restricted_content(text, restricted_patterns, "public repository", "Markdown document")
    sanitized, _ = redact_personal_data(text, personal_data_patterns)
    return sanitized.encode("utf-8")


def split_sections(markdown: str) -> list[tuple[str, str]]:
    sections: list[tuple[str, str]] = []
    title = "Overview"
    lines: list[str] = []
    heading_pattern = re.compile(r"^#{1,6}\s+(.+?)\s*#*\s*$")

    def flush() -> None:
        body = "\n".join(lines).strip()
        if body:
            sections.append((title, body))

    for line in markdown.replace("\r\n", "\n").replace("\r", "\n").split("\n"):
        match = heading_pattern.match(line)
        if match:
            flush()
            title = match.group(1).strip()
            lines = []
        else:
            lines.append(line)
    flush()
    return sections


def split_text(text: str, maximum: int = MAX_CHUNK_CHARS) -> list[str]:
    chunks: list[str] = []
    current = ""
    for line in text.splitlines():
        remaining = line
        while len(remaining) > maximum:
            split_at = remaining.rfind(" ", 0, maximum + 1)
            if split_at <= 0:
                split_at = maximum
            piece, remaining = remaining[:split_at].strip(), remaining[split_at:].strip()
            if piece:
                if current:
                    chunks.append(current)
                    current = ""
                chunks.append(piece)
        candidate = f"{current}\n{remaining}".strip() if current else remaining
        if len(candidate) > maximum:
            if current:
                chunks.append(current)
            current = remaining
        else:
            current = candidate
    if current:
        chunks.append(current)
    return chunks


def document_chunks(
    repository: dict,
    source: dict,
    markdown: str,
    synced_on: date,
) -> list[dict]:
    full_name = repository["full_name"]
    repository_slug = full_name.split("/", 1)[1]
    path = source["path"]
    commit_sha = repository["commit_sha"]
    public_url = f"https://github.com/{full_name}/blob/{commit_sha}/{quote(path, safe='/')}"
    language = repository.get("language")
    license_name = repository.get("license")
    project_id = source["projectId"]
    priority = source["priority"]
    chunks: list[dict] = []

    for section_number, (section_title, section_body) in enumerate(split_sections(markdown), start=1):
        for part_number, text in enumerate(split_text(section_body), start=1):
            title = f"{repository_slug} — {section_title}"
            answer = f"{text}\n\nFonte pública: {public_url}"
            stable_key = f"{full_name}:{path}:{section_number}:{section_title}:{part_number}"
            chunk_id = hashlib.sha256(stable_key.encode()).hexdigest()[:16]
            tags = ["github", repository_slug.lower(), source["category"]]
            if language:
                tags.append(language.lower())
            chunks.append(
                {
                    "id": f"github:{repository_slug.lower()}:{chunk_id}",
                    "title": title,
                    "content": text,
                    "answer": answer,
                    "answerEn": answer,
                    "source": f"github.com/{full_name}/{path}@{commit_sha}",
                    "type": "github-doc",
                    "projectId": project_id,
                    "visibility": "chat-and-page",
                    "updatedAt": synced_on.isoformat(),
                    "trust": "public-repository",
                    "tags": tags,
                    "aliases": [repository_slug, full_name],
                    "suggestions": [],
                    "repository": full_name,
                    "repositoryPath": path,
                    "commitSha": commit_sha,
                    "publicUrl": public_url,
                    "language": language,
                    "license": license_name,
                    "priority": priority,
                }
            )
    return chunks


def synchronize(
    client: GitHubClient,
    allowlist: list[dict],
    denylist: dict,
    secret_patterns: list[re.Pattern[str]],
    synced_at: datetime | None = None,
) -> tuple[list[dict], dict]:
    timestamp = synced_at or datetime.now(UTC)
    output_date = timestamp.date()
    all_chunks: list[dict] = []
    manifest_repositories: list[dict] = []
    excluded_patterns = denylist["excludedPathPatterns"]
    maximum_file_bytes = denylist["maxFileBytes"]
    maximum_files = denylist["maxFilesPerRepository"]
    restricted_patterns = [
        re.compile(pattern, re.IGNORECASE)
        for pattern in denylist["restrictedContentPatterns"]
    ]
    personal_data_patterns = [
        re.compile(pattern, re.IGNORECASE)
        for pattern in denylist["personalDataPatterns"]
    ]

    for source in allowlist:
        full_name = source["fullName"]
        encoded_name = quote(full_name, safe="/")
        metadata = client.get_json(f"{API_ROOT}/repos/{encoded_name}")
        if not isinstance(metadata, dict) or metadata.get("full_name") != full_name:
            raise SyncError(f"GitHub repository identity did not match allowlist entry {full_name}.")
        if metadata.get("private") is not False:
            raise SyncError(f"Repository {full_name} is private or its visibility is unknown.")
        branch = metadata.get("default_branch")
        if not isinstance(branch, str) or not branch:
            raise SyncError(f"Repository {full_name} has no verified default branch.")

        branch_data = client.get_json(
            f"{API_ROOT}/repos/{encoded_name}/branches/{quote(branch, safe='')}"
        )
        commit_sha = branch_data.get("commit", {}).get("sha") if isinstance(branch_data, dict) else None
        tree_sha = branch_data.get("commit", {}).get("commit", {}).get("tree", {}).get("sha") if isinstance(branch_data, dict) else None
        if not isinstance(commit_sha, str) or not isinstance(tree_sha, str):
            raise SyncError(f"Could not resolve a commit and tree for {full_name}.")

        tree_data = client.get_json(
            f"{API_ROOT}/repos/{encoded_name}/git/trees/{quote(tree_sha, safe='')}?recursive=1"
        )
        if not isinstance(tree_data, dict) or tree_data.get("truncated") is True:
            raise SyncError(f"GitHub returned a truncated file tree for {full_name}.")
        tree = tree_data.get("tree")
        if not isinstance(tree, list):
            raise SyncError(f"GitHub returned an invalid file tree for {full_name}.")

        paths = [
            item
            for item in tree
            if isinstance(item, dict)
            and item.get("type") == "blob"
            and item.get("mode") != "120000"
            and isinstance(item.get("path"), str)
            and is_allowed_document(item["path"], excluded_patterns)
        ]
        paths.sort(key=lambda item: (item["path"].lower() != "readme.md", item["path"].lower()))
        if len(paths) > maximum_files:
            raise SyncError(f"{full_name} has more than {maximum_files} eligible documentation files.")

        repo_info = {
            "full_name": full_name,
            "commit_sha": commit_sha,
            "language": metadata.get("language"),
            "license": (metadata.get("license") or {}).get("spdx_id"),
        }
        included_paths: list[str] = []
        repo_chunk_count = 0
        for item in paths:
            path = item["path"]
            if not isinstance(item.get("size"), int) or item["size"] > maximum_file_bytes:
                continue
            raw_url = (
                f"{RAW_ROOT}/{encoded_name}/{quote(commit_sha, safe='')}/{quote(path, safe='/')}"
            )
            body = client.get_bytes(raw_url)
            if len(body) > maximum_file_bytes:
                continue
            try:
                markdown = body.decode("utf-8")
            except UnicodeDecodeError:
                continue
            scan_for_secrets(markdown, secret_patterns, full_name, path)
            scan_for_restricted_content(markdown, restricted_patterns, full_name, path)
            markdown, _ = redact_personal_data(markdown, personal_data_patterns)
            chunks = document_chunks(
                repo_info,
                {
                    **source,
                    "path": path,
                },
                markdown,
                output_date,
            )
            all_chunks.extend(chunks)
            repo_chunk_count += len(chunks)
            included_paths.append(path)

        manifest_repositories.append(
            {
                "fullName": full_name,
                "commitSha": commit_sha,
                "defaultBranch": branch,
                "language": repo_info["language"],
                "license": repo_info["license"],
                "publicUrl": f"https://github.com/{full_name}",
                "includedPaths": included_paths,
                "chunkCount": repo_chunk_count,
            }
        )

    manifest = {
        "syncedAt": timestamp.isoformat(),
        "source": "GitHub unauthenticated public API and raw.githubusercontent.com",
        "repositories": manifest_repositories,
        "chunkCount": len(all_chunks),
    }
    return all_chunks, manifest


def write_json_atomically(path: Path, value: object) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(
        "w",
        encoding="utf-8",
        dir=path.parent,
        delete=False,
    ) as temporary:
        json.dump(value, temporary, ensure_ascii=False, indent=2)
        temporary.write("\n")
        temporary_path = Path(temporary.name)
    temporary_path.chmod(0o644)
    temporary_path.replace(path)


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--offline", action="store_true", help="use only previously cached public responses")
    parser.add_argument("--output", type=Path, default=DEFAULT_OUTPUT)
    parser.add_argument("--manifest", type=Path, default=DEFAULT_MANIFEST)
    parser.add_argument("--cache-dir", type=Path, default=ROOT / ".cache" / f"github-docs-{CACHE_VERSION}")
    return parser.parse_args()


def main() -> int:
    args = parse_args()
    allowlist, denylist, secret_patterns = load_configuration()
    restricted_patterns = [
        re.compile(pattern, re.IGNORECASE)
        for pattern in denylist["restrictedContentPatterns"]
    ]
    personal_data_patterns = [
        re.compile(pattern, re.IGNORECASE)
        for pattern in denylist["personalDataPatterns"]
    ]
    client = GitHubClient(
        args.cache_dir,
        secret_patterns,
        restricted_patterns,
        personal_data_patterns,
        denylist["excludedPathPatterns"],
        offline=args.offline,
    )
    chunks, manifest = synchronize(client, allowlist, denylist, secret_patterns)
    write_json_atomically(args.output, chunks)
    write_json_atomically(args.manifest, manifest)
    print(
        f"Indexed {manifest['chunkCount']} chunks from "
        f"{len(manifest['repositories'])} public allowlisted repositories."
    )
    for repository in manifest["repositories"]:
        print(
            f"{repository['fullName']}@{repository['commitSha'][:12]}: "
            f"{len(repository['includedPaths'])} documents, {repository['chunkCount']} chunks"
        )
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except SyncError as error:
        raise SystemExit(f"GitHub docs sync stopped safely: {error}") from error
