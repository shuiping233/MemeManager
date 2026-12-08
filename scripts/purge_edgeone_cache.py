#!/usr/bin/env python3
"""Purge the docs host cache on Tencent Cloud EdgeOne.

Required environment variables:
    TENCENTCLOUD_SECRET_ID
    TENCENTCLOUD_SECRET_KEY
    EDGEONE_ZONE_ID
    EDGEONE_DOMAIN

Optional:
    EDGEONE_API_ENDPOINT   default: teo.tencentcloudapi.com
                           use teo.intl.tencentcloudapi.com for international sites

API docs:
    https://cloud.tencent.com/document/product/1552/80703
"""

from __future__ import annotations

import hashlib
import hmac
import json
import os
import sys
import time
import urllib.error
import urllib.request
from datetime import datetime, timezone

ACTION = "CreatePurgeTask"
API_VERSION = "2022-09-01"
SERVICE = "teo"
DEFAULT_ENDPOINT = "teo.tencentcloudapi.com"


def _sign(key: bytes, message: str) -> bytes:
    return hmac.new(key, message.encode("utf-8"), hashlib.sha256).digest()


def build_request(
    secret_id: str,
    secret_key: str,
    zone_id: str,
    domain: str,
    endpoint: str = DEFAULT_ENDPOINT,
    timestamp: int | None = None,
) -> urllib.request.Request:
    timestamp = int(time.time()) if timestamp is None else timestamp
    date = datetime.fromtimestamp(timestamp, timezone.utc).strftime("%Y-%m-%d")
    content_type = "application/json; charset=utf-8"
    payload = json.dumps(
        {
            "ZoneId": zone_id,
            "Type": "purge_host",
            "Targets": [domain],
            "Method": "delete",
        },
        ensure_ascii=False,
        separators=(",", ":"),
    ).encode("utf-8")

    canonical_headers = (
        f"content-type:{content_type}\n"
        f"host:{endpoint}\n"
        f"x-tc-action:{ACTION.lower()}"
    )
    signed_headers = "content-type;host;x-tc-action"
    canonical_request = "\n".join(
        [
            "POST",
            "/",
            "",
            canonical_headers,
            signed_headers,
            hashlib.sha256(payload).hexdigest(),
        ]
    )

    scope = f"{date}/{SERVICE}/tc3_request"
    string_to_sign = "\n".join(
        [
            "TC3-HMAC-SHA256",
            str(timestamp),
            scope,
            hashlib.sha256(canonical_request.encode("utf-8")).hexdigest(),
        ]
    )

    secret_date = _sign(("TC3" + secret_key).encode("utf-8"), date)
    secret_service = _sign(secret_date, SERVICE)
    secret_signing = _sign(secret_service, "tc3_request")
    signature = hmac.new(
        secret_signing, string_to_sign.encode("utf-8"), hashlib.sha256
    ).hexdigest()

    request = urllib.request.Request(f"https://{endpoint}/", data=payload, method="POST")
    request.add_header(
        "Authorization",
        f"TC3-HMAC-SHA256 Credential={secret_id}/{scope}, "
        f"SignedHeaders={signed_headers}, Signature={signature}",
    )
    request.add_header("Content-Type", content_type)
    request.add_header("Host", endpoint)
    request.add_header("X-TC-Action", ACTION)
    request.add_header("X-TC-Timestamp", str(timestamp))
    request.add_header("X-TC-Version", API_VERSION)
    return request


def main() -> int:
    secret_id = os.environ.get("TENCENTCLOUD_SECRET_ID", "")
    secret_key = os.environ.get("TENCENTCLOUD_SECRET_KEY", "")
    zone_id = os.environ.get("EDGEONE_ZONE_ID", "")
    domain = os.environ.get("EDGEONE_DOMAIN", "")
    endpoint = os.environ.get("EDGEONE_API_ENDPOINT") or DEFAULT_ENDPOINT

    missing = [
        name
        for name, value in (
            ("TENCENTCLOUD_SECRET_ID", secret_id),
            ("TENCENTCLOUD_SECRET_KEY", secret_key),
            ("EDGEONE_ZONE_ID", zone_id),
            ("EDGEONE_DOMAIN", domain),
        )
        if not value
    ]
    if missing:
        raise SystemExit(f"缺少 EdgeOne 配置: {', '.join(missing)}")

    request = build_request(secret_id, secret_key, zone_id, domain, endpoint)
    try:
        with urllib.request.urlopen(request, timeout=30) as response:
            body = response.read().decode("utf-8", errors="replace")
    except urllib.error.HTTPError as exc:
        detail = exc.read().decode("utf-8", errors="replace")
        raise SystemExit(f"EdgeOne API HTTP {exc.code}: {detail}") from exc

    try:
        data = json.loads(body)
    except json.JSONDecodeError as exc:
        raise SystemExit(f"EdgeOne API 返回非 JSON 内容: {body}") from exc

    result = data.get("Response", {})
    if result.get("Error"):
        raise SystemExit(f"EdgeOne API 错误: {json.dumps(result['Error'], ensure_ascii=False)}")
    failed = result.get("FailedList") or []
    if failed:
        raise SystemExit(f"EdgeOne 清除缓存失败: {json.dumps(failed, ensure_ascii=False)}")

    print(f"EdgeOne 缓存清除任务已提交: JobId={result.get('JobId', 'unknown')}, Domain={domain}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
