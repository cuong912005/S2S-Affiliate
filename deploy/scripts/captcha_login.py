"""Human CAPTCHA input for operator scripts; never bypasses login verification."""
import base64
from pathlib import Path
import sys
import tempfile


def captcha_fields(fetch_challenge):
    """fetch_challenge returns the data from GET /api/v1/auth/captcha."""
    if not sys.stdin.isatty():
        raise RuntimeError("Password login requires a human CAPTCHA. Run interactively or supply an authenticated bearer token.")
    challenge = fetch_challenge()
    prefix = "data:image/png;base64,"
    image = challenge.get("imageDataUrl", "")
    if not image.startswith(prefix):
        raise RuntimeError("Invalid CAPTCHA image returned by server")
    with tempfile.TemporaryDirectory(prefix="s2s-captcha-") as directory:
        path = Path(directory) / "captcha.png"
        path.write_bytes(base64.b64decode(image[len(prefix):], validate=True))
        print(f"Open CAPTCHA image: {path}")
        answer = input("Enter the 6 characters in the image (expires in 2 minutes): ").strip()
    return {"captchaId": challenge["captchaId"], "captchaAnswer": answer}
