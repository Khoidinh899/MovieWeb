"""SEO Đợt A — kiểm tra nội dung và metadata trang phim MoonPhim.

Usage:
    python tests/seo_content_check.py <base_url> [--seed 42] [--csv App_Data/seo/seo_priority_movies.csv]

Lấy 200 URL phim ngẫu nhiên từ <base_url>/sitemap-main.xml + 50 slug đầu từ CSV ưu tiên.
Mỗi URL kiểm tra:
  - Mã 200, canonical = chính nó, không có noindex
  - Title <= 65 ký tự
  - Meta description 100–170 ký tự và có dấu tiếng Việt
  - Đúng 1 thẻ <h1>
  - Mọi khối JSON-LD parse được
"""

from __future__ import annotations

import argparse
import concurrent.futures
import csv
import html
import json
import random
import re
import sys
import urllib.error
import urllib.parse
import urllib.request
import xml.etree.ElementTree as ET
from pathlib import Path

sys.stdout.reconfigure(encoding="utf-8")

CANONICAL_HOST = "https://moonphim.me"
VI_ACCENT_RE = re.compile(
    r"[àáạảãâầấậẩẫăằắặẳẵèéẹẻẽêềếệểễìíịỉĩòóọỏõôồốộổỗơờớợởỡùúụủũưừứựửữỳýỵỷỹđ]",
    re.IGNORECASE,
)
TITLE_RE = re.compile(r"<title[^>]*>(.*?)</title>", re.IGNORECASE | re.DOTALL)
CANONICAL_RE = re.compile(
    r'<link\b[^>]*\brel=["\']canonical["\'][^>]*\bhref=["\']([^"\']*)["\']|'
    r'<link\b[^>]*\bhref=["\']([^"\']*)["\'][^>]*\brel=["\']canonical["\']',
    re.IGNORECASE,
)
META_DESC_RE = re.compile(
    r'<meta\b[^>]*\bname=["\']description["\'][^>]*\bcontent=["\']([^"\']*)["\']|'
    r'<meta\b[^>]*\bcontent=["\']([^"\']*)["\'][^>]*\bname=["\']description["\']',
    re.IGNORECASE,
)
META_ROBOTS_RE = re.compile(
    r'<meta\b[^>]*\bname=["\']robots["\'][^>]*\bcontent=["\']([^"\']*)["\']|'
    r'<meta\b[^>]*\bcontent=["\']([^"\']*)["\'][^>]*\bname=["\']robots["\']',
    re.IGNORECASE,
)
H1_RE = re.compile(r"<h1\b[^>]*>.*?</h1>", re.IGNORECASE | re.DOTALL)
JSONLD_RE = re.compile(
    r'<script\b[^>]*\btype=["\']application/ld\+json["\'][^>]*>(.*?)</script>',
    re.IGNORECASE | re.DOTALL,
)


def norm_space(value: str) -> str:
    return re.sub(r"\s+", " ", html.unescape(value)).strip()


def fetch_url(url: str, timeout: int = 30) -> tuple[int, str, dict[str, str], str]:
    req = urllib.request.Request(url, headers={"User-Agent": "Mozilla/5.0 MoonPhim-SEO-Check/1.0"})
    host = (urllib.parse.urlsplit(url).hostname or "").lower()
    opener = (
        urllib.request.build_opener(urllib.request.ProxyHandler({}))
        if host in ("localhost", "127.0.0.1", "::1")
        else urllib.request.build_opener()
    )
    try:
        with opener.open(req, timeout=timeout) as resp:
            headers = {k.lower(): v for k, v in resp.headers.items()}
            body = resp.read().decode("utf-8", "replace")
            return resp.status, resp.geturl(), headers, body
    except urllib.error.HTTPError as err:
        headers = {k.lower(): v for k, v in err.headers.items()} if err.headers else {}
        body = err.read().decode("utf-8", "replace") if err.fp else ""
        return err.code, err.geturl(), headers, body
    except Exception as exc:
        return 0, url, {}, f"NETWORK_ERROR: {exc}"


def load_sitemap_movie_paths(base_url: str) -> list[str]:
    status, _, _, body = fetch_url(f"{base_url}/sitemap-main.xml", timeout=60)
    if status != 200:
        raise RuntimeError(f"Không tải được {base_url}/sitemap-main.xml (HTTP {status})")
    root = ET.fromstring(body)
    paths: list[str] = []
    seen: set[str] = set()
    for elem in root.iter():
        if elem.tag.endswith("loc") and elem.text:
            parsed = urllib.parse.urlsplit(elem.text.strip())
            path = parsed.path.rstrip("/")
            if path.startswith("/phim/") and path.count("/") == 2 and path not in seen:
                seen.add(path)
                paths.append(path)
    return paths


def load_priority_paths(csv_path: Path, limit: int = 50) -> list[str]:
    if not csv_path.exists():
        raise FileNotFoundError(f"Không tìm thấy CSV ưu tiên: {csv_path}")
    paths: list[str] = []
    seen: set[str] = set()
    with csv_path.open("r", encoding="utf-8-sig", newline="") as f:
        reader = csv.reader(f)
        next(reader, None)  # bỏ header
        for row in reader:
            if len(paths) >= limit:
                break
            if not row:
                continue
            slug = row[0].strip()
            if not slug:
                continue
            path = f"/phim/{slug}"
            if path not in seen:
                seen.add(path)
                paths.append(path)
    return paths


def check_page(base_url: str, path: str, source: str) -> tuple[str, str, list[tuple[str, str]]]:
    encoded_path = urllib.parse.quote(path, safe="/%")
    url = f"{base_url}{encoded_path}"
    status, final_url, headers, body = fetch_url(url)
    failures: list[tuple[str, str]] = []

    if status != 200:
        failures.append(("status", f"HTTP {status}"))
        return path, source, failures

    final_path = urllib.parse.urlsplit(final_url).path.rstrip("/") or "/"
    expected_canonical = f"{CANONICAL_HOST}{urllib.parse.quote(urllib.parse.unquote(final_path), safe='/')}"

    # 1. Canonical = chính nó
    canonicals = [norm_space(m[0] or m[1]) for m in CANONICAL_RE.findall(body)]
    if len(canonicals) != 1 or canonicals[0] != expected_canonical:
        actual = canonicals[0] if canonicals else "<missing>"
        failures.append(("canonical", f"expected={expected_canonical} actual={actual} (count={len(canonicals)})"))

    # 2. Không có noindex
    x_robots = headers.get("x-robots-tag", "")
    meta_robots = " ".join(norm_space(m[0] or m[1]) for m in META_ROBOTS_RE.findall(body))
    if "noindex" in x_robots.lower() or "noindex" in meta_robots.lower():
        failures.append(("noindex", f"x-robots='{x_robots}' meta='{meta_robots}'"))

    # 3. Title <= 65 ký tự
    titles = [norm_space(t) for t in TITLE_RE.findall(body)]
    if not titles or not titles[0]:
        failures.append(("title", "thiếu <title>"))
    elif len(titles[0]) > 65:
        failures.append(("title", f"quá dài ({len(titles[0])} > 65): '{titles[0]}'"))

    # 4. Meta description 100–170 ký tự và có dấu tiếng Việt
    descs = [norm_space(m[0] or m[1]) for m in META_DESC_RE.findall(body)]
    if not descs or not descs[0]:
        failures.append(("description", "thiếu <meta name='description'>"))
    else:
        desc = descs[0]
        if not (100 <= len(desc) <= 170):
            failures.append(("description", f"độ dài {len(desc)} ngoài 100–170: '{desc[:80]}...'"))
        if not VI_ACCENT_RE.search(desc):
            failures.append(("description", f"không có dấu tiếng Việt: '{desc[:80]}...'"))

    # 5. Đúng 1 thẻ <h1>
    h1_count = len(H1_RE.findall(body))
    if h1_count != 1:
        failures.append(("h1", f"có {h1_count} thẻ <h1> (yêu cầu đúng 1)"))

    # 6. JSON-LD parse được
    jsonld_blocks = JSONLD_RE.findall(body)
    if not jsonld_blocks:
        failures.append(("jsonld", "không có JSON-LD"))
    else:
        for idx, block in enumerate(jsonld_blocks, start=1):
            try:
                json.loads(block.strip())
            except json.JSONDecodeError as exc:
                failures.append(("jsonld", f"block #{idx} lỗi JSON: {exc.msg}"))

    return path, source, failures


def main() -> int:
    parser = argparse.ArgumentParser(description="Kiểm tra nội dung và metadata SEO trang phim MoonPhim")
    parser.add_argument("base_url", help="URL gốc của app (vd: http://localhost:5001)")
    parser.add_argument("--sample", type=int, default=200, help="Số URL ngẫu nhiên từ sitemap-main.xml (mặc định 200)")
    parser.add_argument("--priority", type=int, default=50, help="Số slug đầu từ CSV ưu tiên (mặc định 50)")
    parser.add_argument("--seed", type=int, default=None, help="Seed random để tái lập mẫu kiểm tra")
    parser.add_argument("--workers", type=int, default=4, help="Số luồng tải song song (mặc định 4)")
    parser.add_argument(
        "--csv",
        type=Path,
        default=Path(__file__).resolve().parent.parent / "App_Data" / "seo" / "seo_priority_movies.csv",
        help="Đường dẫn file CSV phim ưu tiên",
    )
    args = parser.parse_args()

    base_url = args.base_url.rstrip("/")
    rng = random.Random(args.seed)

    sitemap_paths = load_sitemap_movie_paths(base_url)
    sampled_paths = rng.sample(sitemap_paths, min(args.sample, len(sitemap_paths)))
    priority_paths = load_priority_paths(args.csv, args.priority)

    targets: dict[str, str] = {}
    for p in priority_paths:
        targets[p] = "priority"
    for p in sampled_paths:
        targets[p] = "both" if p in targets else "sitemap"

    print(
        f"Kiểm tra {len(targets)} URL phim tại {base_url} "
        f"({len(sampled_paths)} ngẫu nhiên từ sitemap/{len(sitemap_paths)} tổng + {len(priority_paths)} ưu tiên CSV)..."
    )

    fail_by_category: dict[str, int] = {
        "status": 0,
        "canonical": 0,
        "noindex": 0,
        "title": 0,
        "description": 0,
        "h1": 0,
        "jsonld": 0,
    }
    failed_urls = 0
    total = len(targets)

    with concurrent.futures.ThreadPoolExecutor(max_workers=max(1, args.workers)) as pool:
        futs = [pool.submit(check_page, base_url, path, src) for path, src in targets.items()]
        for fut in concurrent.futures.as_completed(futs):
            path, source, failures = fut.result()
            if failures:
                failed_urls += 1
                reasons = "; ".join(f"{cat}: {msg}" for cat, msg in failures)
                print(f"[FAIL] {path} ({source}) -> {reasons}")
                for cat, _ in failures:
                    fail_by_category[cat] = fail_by_category.get(cat, 0) + 1

    passed_urls = total - failed_urls
    pass_rate = (passed_urls * 100.0 / total) if total else 0.0
    print("-" * 72)
    print(f"Tổng kết: {passed_urls}/{total} URL đạt ({pass_rate:.1f}%), {failed_urls} FAIL.")
    print(
        "Chi tiết lỗi theo mục: "
        + ", ".join(f"{k}={v}" for k, v in fail_by_category.items())
    )

    return 1 if failed_urls > 0 else 0


if __name__ == "__main__":
    sys.exit(main())
