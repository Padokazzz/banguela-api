#!/usr/bin/env python3
"""Synchronize README and docs from the explicit public GitHub allowlist."""

from __future__ import annotations

import argparse
import base64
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
CACHE_VERSION = "v3"
MAX_CHUNK_CHARS = 700
SOURCE_DECLARATIONS = {
    ".cs": [
        (
            "type",
            re.compile(
                r"^\s*(?:(?:public|internal|private|protected|static|abstract|sealed|partial|async|virtual|override|new)\s+)*(?:class|interface|enum|record|struct|delegate)\s+([A-Za-z_]\w*)"
            ),
        ),
        (
            "method",
            re.compile(
                r"^\s*(?:(?:public|internal|private|protected|static|async|virtual|override|sealed|new|partial|extern|unsafe)\s+)+[\w<>,?.\[\]\s]+\s+([A-Za-z_]\w*)\s*\("
            ),
        ),
    ],
    ".csproj": [],
    ".ts": [
        (
            "type",
            re.compile(r"^\s*(?:export\s+)?(?:default\s+)?(?:abstract\s+)?(?:class|interface|type|enum)\s+([A-Za-z_$][\w$]*)"),
        ),
        (
            "function",
            re.compile(r"^\s*(?:export\s+)?(?:default\s+)?(?:async\s+)?function\s+([A-Za-z_$][\w$]*)"),
        ),
        (
            "binding",
            re.compile(r"^\s*(?:export\s+)?(?:const|let|var)\s+([A-Za-z_$][\w$]*)\s*="),
        ),
    ],
    ".tsx": [
        (
            "type",
            re.compile(r"^\s*(?:export\s+)?(?:default\s+)?(?:abstract\s+)?(?:class|interface|type|enum)\s+([A-Za-z_$][\w$]*)"),
        ),
        (
            "function",
            re.compile(r"^\s*(?:export\s+)?(?:default\s+)?(?:async\s+)?function\s+([A-Za-z_$][\w$]*)"),
        ),
        (
            "binding",
            re.compile(r"^\s*(?:export\s+)?(?:const|let|var)\s+([A-Za-z_$][\w$]*)\s*="),
        ),
    ],
    ".js": [
        (
            "type",
            re.compile(r"^\s*(?:export\s+)?(?:default\s+)?class\s+([A-Za-z_$][\w$]*)"),
        ),
        (
            "function",
            re.compile(r"^\s*(?:export\s+)?(?:default\s+)?(?:async\s+)?function\s+([A-Za-z_$][\w$]*)"),
        ),
        (
            "binding",
            re.compile(r"^\s*(?:export\s+)?(?:const|let|var)\s+([A-Za-z_$][\w$]*)\s*="),
        ),
    ],
    ".jsx": [
        (
            "type",
            re.compile(r"^\s*(?:export\s+)?(?:default\s+)?class\s+([A-Za-z_$][\w$]*)"),
        ),
        (
            "function",
            re.compile(r"^\s*(?:export\s+)?(?:default\s+)?(?:async\s+)?function\s+([A-Za-z_$][\w$]*)"),
        ),
        (
            "binding",
            re.compile(r"^\s*(?:export\s+)?(?:const|let|var)\s+([A-Za-z_$][\w$]*)\s*="),
        ),
    ],
    ".mjs": [
        (
            "type",
            re.compile(r"^\s*(?:export\s+)?(?:default\s+)?class\s+([A-Za-z_$][\w$]*)"),
        ),
        (
            "function",
            re.compile(r"^\s*(?:export\s+)?(?:default\s+)?(?:async\s+)?function\s+([A-Za-z_$][\w$]*)"),
        ),
        (
            "binding",
            re.compile(r"^\s*(?:export\s+)?(?:const|let|var)\s+([A-Za-z_$][\w$]*)\s*="),
        ),
    ],
    ".py": [
        ("function", re.compile(r"^\s*(?:async\s+)?def\s+([A-Za-z_]\w*)")),
        ("type", re.compile(r"^\s*class\s+([A-Za-z_]\w*)")),
    ],
    ".sql": [
        (
            "database-object",
            re.compile(
                r"^\s*CREATE\s+(?:OR\s+REPLACE\s+)?(?:TABLE|VIEW|FUNCTION|PROCEDURE|INDEX)\s+(?:IF\s+NOT\s+EXISTS\s+)?[`\"\w.]+",
                re.IGNORECASE,
            ),
        ),
    ],
}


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
        allowlist: list[dict],
        offline: bool = False,
        denylist: dict | None = None,
    ) -> None:
        self.cache_dir = cache_dir
        self.secret_patterns = secret_patterns
        self.restricted_patterns = restricted_patterns
        self.personal_data_patterns = personal_data_patterns
        self.excluded_path_patterns = excluded_path_patterns
        self.allowlist = allowlist
        self.denylist = denylist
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
                self.allowlist,
                self.denylist,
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
                    self.allowlist,
                    self.denylist,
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
                        self.allowlist,
                        self.denylist,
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
            self.allowlist,
            self.denylist,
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
    if any(
        not isinstance(entry.get("allowedPathPatterns"), list)
        or not entry["allowedPathPatterns"]
        or not all(isinstance(pattern, str) for pattern in entry["allowedPathPatterns"])
        or any(
            pattern.startswith("/") or ".." in pattern.split("/")
            for pattern in entry["allowedPathPatterns"]
        )
        or not isinstance(entry.get("excludedPathPatterns", []), list)
        or not all(isinstance(pattern, str) for pattern in entry.get("excludedPathPatterns", []))
        or any(
            pattern.startswith("/") or ".." in pattern.split("/")
            for pattern in entry.get("excludedPathPatterns", [])
        )
        or (
            "pathPriorityPatterns" in entry
            and (
                not isinstance(entry["pathPriorityPatterns"], list)
                or not all(isinstance(pattern, str) for pattern in entry["pathPriorityPatterns"])
                or any(
                    pattern.startswith("/") or ".." in pattern.split("/")
                    for pattern in entry["pathPriorityPatterns"]
                )
            )
        )
        or not isinstance(entry.get("priority"), int)
        or not isinstance(entry.get("codePriority"), int)
        for entry in allowlist
    ):
        raise SyncError("Every repository needs explicit allowed paths and priorities.")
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
        path_matches_pattern(normalized, pattern) for pattern in excluded_patterns
    )


def path_matches_pattern(path: str, pattern: str) -> bool:
    expression = ["^"]
    index = 0
    while index < len(pattern):
        if pattern.startswith("**/", index):
            expression.append("(?:.*/)?")
            index += 3
        elif pattern.startswith("**", index):
            expression.append(".*")
            index += 2
        elif pattern[index] == "*":
            expression.append("[^/]*")
            index += 1
        elif pattern[index] == "?":
            expression.append("[^/]")
            index += 1
        else:
            expression.append(re.escape(pattern[index]))
            index += 1
    expression.append("$")
    return re.match("".join(expression), path) is not None


def path_priority(path: str, source: dict) -> int:
    for index, pattern in enumerate(source.get("pathPriorityPatterns", [])):
        if path_matches_pattern(path, pattern):
            return index
    return len(source.get("pathPriorityPatterns", []))


def is_allowed_source_file(
    repository: dict,
    path: str,
    allowlist: list[dict],
    denylist: dict,
) -> bool:
    normalized = str(PurePosixPath(path))
    if normalized.startswith("/") or ".." in PurePosixPath(normalized).parts:
        return False
    source = next(
        (entry for entry in allowlist if entry["fullName"] == repository["fullName"]),
        None,
    )
    if source is None:
        return False
    excluded_patterns = denylist["excludedPathPatterns"] + source.get("excludedPathPatterns", [])
    if any(path_matches_pattern(normalized, pattern) for pattern in excluded_patterns):
        return False
    allowed_patterns = source["allowedPathPatterns"]
    if not any(path_matches_pattern(normalized, pattern) for pattern in allowed_patterns):
        return False

    suffix = PurePosixPath(normalized).suffix.lower()
    allowed_extensions = {extension.lower() for extension in denylist["allowedCodeExtensions"]}
    allowed_extensionless = set(denylist["allowedExtensionlessFiles"])
    explicitly_named = normalized in allowed_patterns
    return (
        explicitly_named
        or suffix in allowed_extensions
        or PurePosixPath(normalized).name in allowed_extensionless
    )


def repository_for_api_url(url: str, allowlist: list[dict]) -> dict | None:
    path_parts = urlsplit(url).path.strip("/").split("/")
    if len(path_parts) < 3 or path_parts[0] != "repos":
        return None
    full_name = "/".join(path_parts[1:3])
    return next((entry for entry in allowlist if entry["fullName"] == full_name), None)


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
    allowlist: list[dict] | None = None,
    denylist: dict | None = None,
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
            repository = repository_for_api_url(url, allowlist or [])
            tree_items = response.get("tree", [])
            if not isinstance(tree_items, list):
                return None
            safe_paths = []
            for item in tree_items:
                if not isinstance(item, dict):
                    continue
                path = item.get("path")
                if (
                    not isinstance(path, str)
                    or item.get("type") != "blob"
                    or item.get("mode") == "120000"
                ):
                    continue
                if allowlist:
                    if repository is None:
                        continue
                    if not is_allowed_source_file(
                        repository,
                        path,
                        allowlist,
                        denylist
                        or {
                            "excludedPathPatterns": excluded_path_patterns or [],
                            "allowedCodeExtensions": [],
                            "allowedExtensionlessFiles": [],
                        },
                    ):
                        continue
                elif not is_allowed_document(path, excluded_path_patterns or []):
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
    if any(pattern.search(text) for pattern in restricted_patterns):
        return None
    raw_path_parts = urlsplit(url).path.strip("/").split("/")
    source_path = "/".join(raw_path_parts[3:]) if len(raw_path_parts) >= 4 else ""
    suffix = PurePosixPath(source_path).suffix.lower()
    if suffix not in {".md", ".mdx"} and any(
        pattern.search(text) for pattern in personal_data_patterns
    ):
        return None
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
                    "symbol": section_title,
                    "lineNumber": None,
                }
            )
    return chunks


def extract_source_symbols(path: str, text: str) -> list[tuple[str, str, int]]:
    suffix = PurePosixPath(path).suffix.lower()
    patterns = SOURCE_DECLARATIONS.get(suffix, [])
    symbols: list[tuple[str, str, int]] = []
    for line_number, line in enumerate(text.splitlines(), start=1):
        for kind, pattern in patterns:
            match = pattern.search(line)
            if match:
                symbol = match.group(1)
                if suffix == ".sql":
                    sql_match = re.search(
                        r"\bCREATE\s+(?:OR\s+REPLACE\s+)?(?:TABLE|VIEW|FUNCTION|PROCEDURE|INDEX)\s+(?:IF\s+NOT\s+EXISTS\s+)?([`\"\w.]+)",
                        line,
                        re.IGNORECASE,
                    )
                    symbol = sql_match.group(1).strip('`"') if sql_match else symbol
                symbols.append((kind, symbol, line_number))
                break

    if not symbols:
        symbols.append(("file", PurePosixPath(path).stem or PurePosixPath(path).name, 1))
    return symbols


def source_code_chunks(
    repository: dict,
    source: dict,
    path: str,
    text: str,
    synced_on: date,
) -> list[dict]:
    lines = text.splitlines()
    symbols = extract_source_symbols(path, text)
    if symbols[0][2] > 1:
        symbols.insert(0, ("module", PurePosixPath(path).stem, 1))

    repository_name = repository["full_name"]
    repository_slug = repository_name.split("/", 1)[1]
    legacy_label = source["category"] == "legacy-study"
    project_label = f"{repository_slug} — estudo/projeto antigo" if legacy_label else repository_slug
    project_id = source["projectId"]
    language = source_language(path, repository.get("language"))
    chunks: list[dict] = []
    for symbol_index, (symbol_kind, symbol, start_line) in enumerate(symbols):
        end_line = symbols[symbol_index + 1][2] - 1 if symbol_index + 1 < len(symbols) else len(lines)
        section = "\n".join(lines[start_line - 1:end_line]).strip()
        if not section:
            continue
        url = (
            f"https://github.com/{repository_name}/blob/{repository['commit_sha']}/"
            f"{quote(path, safe='/')}#L{start_line}"
        )
        for part_number, snippet in enumerate(split_text(section), start=1):
            stable_key = f"{repository_name}:{path}:{symbol_kind}:{symbol}:{start_line}:{part_number}"
            chunk_id = hashlib.sha256(stable_key.encode()).hexdigest()[:16]
            chunks.append(
                {
                    "id": f"github-code:{repository_slug.lower()}:{chunk_id}",
                    "title": f"{project_label} — {symbol} ({symbol_kind})",
                    "content": f"{repository_slug} {path} {symbol} {symbol_kind}\n{snippet}",
                    "answer": (
                        f"O código público de {project_label} define o símbolo {symbol} "
                        f"({symbol_kind}) em {path}. Fonte: {url}"
                    ),
                    "answerEn": (
                        f"The public {project_label} code defines {symbol} ({symbol_kind}) "
                        f"in {path}. Source: {url}"
                    ),
                    "source": f"github.com/{repository_name}/{path}@{repository['commit_sha']}",
                    "type": "github-code",
                    "projectId": project_id,
                    "visibility": "chat-and-page",
                    "updatedAt": synced_on.isoformat(),
                    "trust": "public-repository",
                    "tags": [
                        "github",
                        repository_slug.lower(),
                        source["category"],
                        "source-code",
                        language.lower(),
                    ],
                    "aliases": [repository_slug, repository_name, symbol],
                    "suggestions": [],
                    "repository": repository_name,
                    "repositoryPath": path,
                    "commitSha": repository["commit_sha"],
                    "publicUrl": url,
                    "language": language,
                    "license": repository.get("license"),
                    "priority": source["codePriority"],
                    "symbol": symbol,
                    "lineNumber": start_line,
                }
            )
    return chunks


def source_language(path: str, repository_language: str | None) -> str:
    suffix = PurePosixPath(path).suffix.lower()
    languages = {
        ".cs": "C#",
        ".csproj": "XML",
        ".sln": "Visual Studio solution",
        ".slnx": "XML",
        ".ts": "TypeScript",
        ".tsx": "TypeScript React",
        ".js": "JavaScript",
        ".jsx": "JavaScript React",
        ".mjs": "JavaScript",
        ".json": "JSON",
        ".py": "Python",
        ".toml": "TOML",
        ".yaml": "YAML",
        ".yml": "YAML",
        ".sql": "SQL",
        ".sh": "Shell",
        ".css": "CSS",
        ".html": "HTML",
    }
    return languages.get(suffix, repository_language or "Text")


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
    maximum_file_bytes = denylist["maxFileBytes"]
    maximum_document_files = denylist["maxFilesPerRepository"]
    maximum_source_files = denylist["maxSourceFilesPerRepository"]
    maximum_total_code_chunks = denylist["maxCodeChunksTotal"]
    maximum_code_chunks = denylist["maxCodeChunksPerRepository"]
    total_code_chunk_count = 0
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
        repository_url = f"{API_ROOT}/repos/{encoded_name}"
        try:
            metadata = client.get_json(repository_url)
        except SyncError as error:
            if "HTTP 404" not in str(error):
                raise
            manifest_repositories.append(
                {
                    "fullName": full_name,
                    "status": "not-found",
                    "unmatchedAuthorizedPatterns": source["allowedPathPatterns"],
                    "includedPaths": [],
                    "excludedFiles": [],
                    "chunkCount": 0,
                }
            )
            continue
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
            and is_allowed_source_file(source, item["path"], allowlist, denylist)
        ]
        paths.sort(
            key=lambda item: (
                PurePosixPath(item["path"]).suffix.lower() not in {".md", ".mdx"},
                item["path"].lower() != "readme.md",
                path_priority(item["path"], source),
                item["path"].lower(),
            )
        )
        document_paths = [
            item for item in paths
            if PurePosixPath(item["path"]).suffix.lower() in {".md", ".mdx"}
        ]
        code_paths = [item for item in paths if item not in document_paths]
        if len(document_paths) > maximum_document_files:
            raise SyncError(f"{full_name} has more than {maximum_document_files} eligible Markdown documents.")

        unmatched_patterns = [
            pattern for pattern in source["allowedPathPatterns"]
            if not any(path_matches_pattern(item["path"], pattern) for item in paths)
        ]
        excluded_files = [
            {"path": item["path"], "reason": "source-file-limit"}
            for item in code_paths[maximum_source_files:]
        ]
        paths = document_paths + code_paths[:maximum_source_files]

        repo_info = {
            "full_name": full_name,
            "commit_sha": commit_sha,
            "language": metadata.get("language"),
            "license": (metadata.get("license") or {}).get("spdx_id")
            if isinstance(metadata.get("license"), dict)
            else None,
            "priority": source["priority"],
            "code_priority": source["codePriority"],
        }
        included_paths: list[str] = []
        repo_chunk_count = 0
        repo_code_chunk_count = 0
        for item in paths:
            path = item["path"]
            is_markdown = PurePosixPath(path).suffix.lower() in {".md", ".mdx"}
            if not is_markdown and total_code_chunk_count >= maximum_total_code_chunks:
                excluded_files.append({"path": path, "reason": "global-code-chunk-limit"})
                continue
            if not is_markdown and repo_code_chunk_count >= maximum_code_chunks:
                excluded_files.append({"path": path, "reason": "code-chunk-limit"})
                continue
            if not isinstance(item.get("size"), int) or item["size"] > maximum_file_bytes:
                excluded_files.append({"path": path, "reason": "file-size-limit"})
                continue
            raw_url = (
                f"{RAW_ROOT}/{encoded_name}/{quote(commit_sha, safe='')}/{quote(path, safe='/')}"
            )
            try:
                body = client.get_bytes(raw_url)
            except SyncError as error:
                is_markdown = PurePosixPath(path).suffix.lower() in {".md", ".mdx"}
                if "Potential credential" not in str(error) or is_markdown:
                    raise
                excluded_files.append({"path": path, "reason": "potential-credential-review"})
                continue
            if len(body) > maximum_file_bytes:
                excluded_files.append({"path": path, "reason": "file-size-limit"})
                continue
            try:
                text = body.decode("utf-8")
            except UnicodeDecodeError:
                excluded_files.append({"path": path, "reason": "not-utf8-text"})
                continue
            try:
                scan_for_secrets(text, secret_patterns, full_name, path)
            except SyncError:
                if is_markdown:
                    raise
                excluded_files.append({"path": path, "reason": "potential-credential-review"})
                continue
            if any(pattern.search(text) for pattern in restricted_patterns):
                excluded_files.append({"path": path, "reason": "chat-only-content-review"})
                continue
            text, redacted_count = redact_personal_data(text, personal_data_patterns)
            if redacted_count and not is_markdown:
                excluded_files.append({"path": path, "reason": "personal-data-review"})
                continue
            if is_markdown:
                chunks = document_chunks(
                    repo_info,
                    {**source, "path": path, "priority": source["priority"]},
                    text,
                    output_date,
                )
            else:
                chunks = source_code_chunks(
                    {
                        **repo_info,
                        "codePriority": source["codePriority"],
                    },
                    source,
                    path,
                    text,
                    output_date,
                )
                if total_code_chunk_count + len(chunks) > maximum_total_code_chunks:
                    excluded_files.append({"path": path, "reason": "global-code-chunk-limit"})
                    continue
                if repo_code_chunk_count + len(chunks) > maximum_code_chunks:
                    excluded_files.append({"path": path, "reason": "code-chunk-limit"})
                    continue
                repo_code_chunk_count += len(chunks)
                total_code_chunk_count += len(chunks)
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
                "unmatchedAuthorizedPatterns": unmatched_patterns,
                "excludedFiles": excluded_files,
                "codeChunkCount": repo_code_chunk_count,
                "chunkCount": repo_chunk_count,
            }
        )

    manifest = {
        "syncedAt": timestamp.isoformat(),
        "source": "GitHub unauthenticated public API and raw.githubusercontent.com",
        "repositories": manifest_repositories,
        "chunkCount": len(all_chunks),
        "codeChunkCount": sum(repository.get("codeChunkCount", 0) for repository in manifest_repositories),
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
        allowlist,
        offline=args.offline,
        denylist=denylist,
    )
    chunks, manifest = synchronize(client, allowlist, denylist, secret_patterns)
    write_json_atomically(args.output, chunks)
    write_json_atomically(args.manifest, manifest)
    print(
        f"Indexed {manifest['chunkCount']} chunks from "
        f"{len(manifest['repositories'])} public allowlisted repositories."
    )
    for repository in manifest["repositories"]:
        if repository.get("status") == "not-found":
            print(f"{repository['fullName']}: repository not found; no files indexed")
            continue
        print(
            f"{repository['fullName']}@{repository['commitSha'][:12]}: "
            f"{len(repository['includedPaths'])} files, {repository['chunkCount']} chunks"
        )
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except SyncError as error:
        raise SystemExit(f"GitHub docs sync stopped safely: {error}") from error
