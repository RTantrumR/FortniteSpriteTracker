"""Windows DPAPI: encrypt bytes so only this Windows user on this PC can decrypt them."""
import ctypes
from ctypes import wintypes


class _Blob(ctypes.Structure):
    _fields_ = [("cbData", wintypes.DWORD), ("pbData", ctypes.POINTER(ctypes.c_char))]


_crypt32 = ctypes.windll.crypt32
_kernel32 = ctypes.windll.kernel32
_ENTROPY = b"FortniteSpriteTracker"


def _blob(data: bytes):
    """Return (blob, buffer); the caller must keep the buffer alive while the blob is used."""
    buf = ctypes.create_string_buffer(data, len(data))
    return _Blob(len(data), ctypes.cast(buf, ctypes.POINTER(ctypes.c_char))), buf


def _call(fn, data: bytes) -> bytes:
    out = _Blob()
    inp, _keep1 = _blob(data)
    entropy, _keep2 = _blob(_ENTROPY)
    if not fn(ctypes.byref(inp), None, ctypes.byref(entropy), None, None, 0, ctypes.byref(out)):
        raise OSError(ctypes.get_last_error() or "DPAPI call failed")
    try:
        return ctypes.string_at(out.pbData, out.cbData)
    finally:
        _kernel32.LocalFree(out.pbData)


def protect(data: bytes) -> bytes:
    return _call(_crypt32.CryptProtectData, data)


def unprotect(data: bytes) -> bytes:
    return _call(_crypt32.CryptUnprotectData, data)
