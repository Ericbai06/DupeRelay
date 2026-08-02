import json
import os
from pathlib import Path
import re
import tempfile
from typing import Any


PROTOCOL_VERSION = 1
MAILBOX_RELATIVE = Path("ONI_Together") / "AgentBridge" / "v1"
MAX_REQUEST_BYTES = 64 * 1024
MAX_RESPONSE_BYTES = 1024 * 1024
REQUEST_ID_PATTERN = re.compile(r"^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$")
OP_PATTERN = re.compile(
    r"^(?:capabilities|screenshot|(?:query|action|session)\.[a-z][a-z0-9_-]*"
    r"(?:\.[a-z][a-z0-9_-]*)*|test\.[A-Za-z][A-Za-z0-9_.-]*)$")


class ControlProtocolError(ValueError):
    def __init__(self, code: str, message: str, retryable: bool = False,
                 details: dict[str, Any] | None = None):
        super().__init__(message)
        self.code = code
        self.retryable = retryable
        self.details = details or {}

    def as_error(self) -> dict[str, Any]:
        error: dict[str, Any] = {
            "code": self.code,
            "message": str(self),
            "retryable": self.retryable,
        }
        if self.details:
            error["details"] = self.details
        return error


class MailboxPaths:
    def __init__(self, persistent_data_path):
        self.root = persistent_data_path / MAILBOX_RELATIVE
        self.requests = self.root / "requests"
        self.work = self.root / "work"
        self.responses = self.root / "responses"
        self.artifacts = self.root / "artifacts"

    def request(self, request_id: str):
        validate_request_id(request_id)
        return self.requests / f"{request_id}.json"

    def response(self, request_id: str):
        validate_request_id(request_id)
        return self.responses / f"{request_id}.json"


def validate_request_id(request_id: Any) -> str:
    if not isinstance(request_id, str) or REQUEST_ID_PATTERN.fullmatch(request_id) is None:
        raise ControlProtocolError("invalid_request_id", "invalid request id")
    return request_id


def validate_operation(op: Any) -> str:
    if not isinstance(op, str) or len(op) > 64 or OP_PATTERN.fullmatch(op) is None:
        raise ControlProtocolError("invalid_operation", "invalid control operation")
    return op


def make_request(request_id: str, op: str,
                 args: dict[str, Any] | None = None) -> dict[str, Any]:
    request = {
        "v": PROTOCOL_VERSION,
        "id": validate_request_id(request_id),
        "op": validate_operation(op),
        "args": {} if args is None else args,
    }
    return validate_request(request)


def validate_request(value: Any) -> dict[str, Any]:
    if not isinstance(value, dict) or set(value) != {"v", "id", "op", "args"}:
        raise ControlProtocolError("invalid_request", "request fields do not match v1")
    if value["v"] != PROTOCOL_VERSION:
        raise ControlProtocolError("unsupported_version", "unsupported protocol version")
    validate_request_id(value["id"])
    validate_operation(value["op"])
    if not isinstance(value["args"], dict):
        raise ControlProtocolError("invalid_arguments", "args must be a JSON object")
    return value


def validate_response(value: Any, expected_id: str | None = None) -> dict[str, Any]:
    if not isinstance(value, dict):
        raise ControlProtocolError("invalid_response", "response must be a JSON object")
    required = {"v", "id", "ok"}
    if not required.issubset(value) or value["v"] != PROTOCOL_VERSION:
        raise ControlProtocolError("invalid_response", "response header does not match v1")
    request_id = validate_request_id(value["id"])
    if expected_id is not None and request_id != expected_id:
        raise ControlProtocolError("response_id_mismatch", "response id does not match request")
    if not isinstance(value["ok"], bool):
        raise ControlProtocolError("invalid_response", "response ok must be boolean")
    expected_payload = "result" if value["ok"] else "error"
    forbidden_payload = "error" if value["ok"] else "result"
    if set(value) != required | {expected_payload} or forbidden_payload in value:
        raise ControlProtocolError("invalid_response", "response payload does not match ok")
    if not value["ok"]:
        validate_error(value["error"])
    return value


def validate_error(value: Any) -> dict[str, Any]:
    if not isinstance(value, dict):
        raise ControlProtocolError("invalid_response", "error must be a JSON object")
    if not isinstance(value.get("code"), str) or not value["code"]:
        raise ControlProtocolError("invalid_response", "error code is required")
    if not isinstance(value.get("message"), str) or not value["message"]:
        raise ControlProtocolError("invalid_response", "error message is required")
    if "retryable" in value and not isinstance(value["retryable"], bool):
        raise ControlProtocolError("invalid_response", "error retryable must be boolean")
    return value


def encode_json(value: Any) -> str:
    encoded = json.dumps(value, ensure_ascii=False, separators=(",", ":")) + "\n"
    if len(encoded.encode("utf-8")) > MAX_REQUEST_BYTES:
        raise ControlProtocolError(
            "request_too_large", "control request exceeds 64 KiB")
    return encoded


def decode_json(text: str, expected_id: str | None = None) -> dict[str, Any]:
    validate_response_size(len(text.encode("utf-8")))
    try:
        value = json.loads(text)
    except json.JSONDecodeError as error:
        raise ControlProtocolError("invalid_json", "response is not valid JSON") from error
    return validate_response(value, expected_id)


def validate_response_size(size: Any) -> int:
    if not isinstance(size, int) or isinstance(size, bool) or size < 0:
        raise ControlProtocolError(
            "invalid_response", "response size must be a non-negative integer")
    if size > MAX_RESPONSE_BYTES:
        raise ControlProtocolError(
            "response_too_large",
            "control response exceeds 1 MiB",
            details={"bytes": size, "maxBytes": MAX_RESPONSE_BYTES},
        )
    return size


def atomic_write_json(path: Path, value: Any) -> None:
    payload = encode_json(value)
    path.parent.mkdir(parents=True, exist_ok=True)
    if path.exists():
        raise ControlProtocolError("request_id_conflict", "request path already exists")
    handle, temporary = tempfile.mkstemp(
        prefix=f".{path.stem}.", suffix=".tmp", dir=path.parent)
    temporary_path = Path(temporary)
    try:
        with os.fdopen(handle, "w", encoding="utf-8", newline="\n") as stream:
            stream.write(payload)
            stream.flush()
            os.fsync(stream.fileno())
        os.replace(temporary_path, path)
    except Exception:
        temporary_path.unlink(missing_ok=True)
        raise
