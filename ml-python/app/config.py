"""Runtime configuration for the internal ML service.

The service is never exposed to the internet. Every request except ``/health`` must carry the
shared internal API key from ``ML_INTERNAL_API_KEY`` (see ``.env.example``). Secrets come only
from the environment; there are no defaults for the key on purpose.
"""

from __future__ import annotations

import os

DEFAULT_HOST = "127.0.0.1"
DEFAULT_PORT = 8000


def get_internal_api_key() -> str:
    """Returns the configured internal API key, or an empty string when it is not set."""
    return (os.getenv("ML_INTERNAL_API_KEY") or "").strip()


def get_host() -> str:
    return (os.getenv("ML_HOST") or DEFAULT_HOST).strip()


def get_port() -> int:
    raw = (os.getenv("ML_PORT") or "").strip()
    try:
        return int(raw) if raw else DEFAULT_PORT
    except ValueError:
        return DEFAULT_PORT
