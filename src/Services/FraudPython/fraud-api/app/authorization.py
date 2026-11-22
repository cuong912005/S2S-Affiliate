"""Declarative permissions backed by the same .NET policy handler as Core APIs.

The service validates the bearer token on every protected request, including
signature, expiry and token-version revocation. No gateway headers are trusted.
"""
import os
from urllib.parse import urlsplit
from uuid import UUID

import httpx
from fastapi import Header, HTTPException, Request


class Permission:
    def __init__(self, permission: str) -> None:
        self.permission = permission

    # Hỏi Core kiểm quyền mỗi request để việc thu hồi token có hiệu lực cả với dịch vụ Python.
    async def __call__(self, request: Request, authorization: str | None = Header(default=None)) -> None:
        scheme, _, token = (authorization or "").partition(" ")
        if scheme.lower() != "bearer" or not token.strip():
            raise HTTPException(401, "Bearer authentication is required", headers={"WWW-Authenticate": "Bearer"})

        base_url = os.getenv("AUTH_MANAGEMENT_URL", "http://core-management-api:8080").rstrip("/")
        parsed = urlsplit(base_url)
        if parsed.scheme not in {"http", "https"} or not parsed.hostname or parsed.username or parsed.password or parsed.query or parsed.fragment:
            raise HTTPException(503, "Authorization service configuration is invalid")
        try:
            async with httpx.AsyncClient(timeout=5, follow_redirects=False, trust_env=False) as client:
                response = await client.post(
                    base_url + "/api/v1/auth/authorize",
                    headers={"Authorization": authorization},
                    json={"permission": self.permission},
                )
        except httpx.HTTPError:
            raise HTTPException(503, "Authorization service is unavailable") from None

        if response.status_code == 401:
            raise HTTPException(401, "Token is invalid, expired or revoked", headers={"WWW-Authenticate": "Bearer"})
        if response.status_code == 403:
            raise HTTPException(403, "Permission is required")
        if response.status_code != 200:
            raise HTTPException(503, "Authorization service is unavailable")
        try:
            payload = response.json()
            user = payload["data"]
            UUID(user["userId"])
            permissions = user["permissions"]
            if payload.get("success") is not True or not isinstance(permissions, list) or self.permission not in permissions:
                raise ValueError("Invalid authorization response")
        except (KeyError, TypeError, ValueError):
            raise HTTPException(503, "Authorization response is invalid") from None
        request.state.authenticated_user = user
