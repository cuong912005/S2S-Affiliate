"""Send a signed demo postback and save its matching reconciliation workbook."""

import argparse
import hashlib
import hmac
import json
import re
import time
import uuid
import zipfile
from datetime import datetime, timezone
from getpass import getpass
from pathlib import Path
from urllib.error import HTTPError, URLError
from urllib.parse import parse_qs, quote, urlsplit
from urllib.request import Request, urlopen
from xml.sax.saxutils import escape


ORIGIN = "https://103.77.208.178"
OUTPUT_DIR = Path(__file__).resolve().parents[2] / "outputs" / "demo-postback"
HEADERS = ("order_id", "status", "order_amount", "currency", "converted_at")


def write_workbook(path, orders):
    """Create the same XLSX import format used by the reconciliation acceptance test."""
    path.parent.mkdir(parents=True, exist_ok=True)
    sheet_rows = []
    for row_number, row in enumerate([HEADERS, *orders], 1):
        cells = []
        for column, value in zip("ABCDE", row):
            ref = f"{column}{row_number}"
            if column == "C" and row_number > 1:
                cells.append(f'<c r="{ref}"><v>{escape(str(value))}</v></c>')
            else:
                cells.append(f'<c r="{ref}" t="inlineStr"><is><t>{escape(str(value))}</t></is></c>')
        sheet_rows.append(f'<row r="{row_number}">{"".join(cells)}</row>')

    sheet = (
        '<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">'
        '<cols><col min="1" max="1" width="24" customWidth="1"/>'
        '<col min="2" max="4" width="16" customWidth="1"/>'
        '<col min="5" max="5" width="28" customWidth="1"/></cols>'
        f'<sheetData>{"".join(sheet_rows)}</sheetData></worksheet>'
    )
    with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED) as workbook:
        workbook.writestr(
            "[Content_Types].xml",
            '<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">'
            '<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>'
            '<Default Extension="xml" ContentType="application/xml"/>'
            '<Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>'
            '<Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>'
            '</Types>',
        )
        workbook.writestr(
            "_rels/.rels",
            '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">'
            '<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>'
            '</Relationships>',
        )
        workbook.writestr(
            "xl/workbook.xml",
            '<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" '
            'xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">'
            '<sheets><sheet name="Orders" sheetId="1" r:id="rId1"/></sheets></workbook>',
        )
        workbook.writestr(
            "xl/_rels/workbook.xml.rels",
            '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">'
            '<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>'
            '</Relationships>',
        )
        workbook.writestr("xl/worksheets/sheet1.xml", sheet)


def parse_click_id(value):
    if "://" in value:
        value = parse_qs(urlsplit(value).query).get("click_id", [""])[0]
    if not re.fullmatch(r"clk_[A-Za-z0-9_]+", value):
        raise ValueError("Click ID khong hop le. Hay mo tracking link va sao chep URL sau chuyen huong.")
    return value


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--amount", type=int, default=1000000, help="Order amount in VND")
    args = parser.parse_args()
    if not 0 < args.amount <= 9999999999999999:
        parser.error("--amount must be a positive integer within the database amount range")

    campaign = input("Campaign code: ").strip()
    if not campaign:
        raise ValueError("Campaign code is required.")
    click = parse_click_id(input("Click ID or landing URL: ").strip())
    api_key = getpass("API key: ").strip()
    secret = getpass("Secret: ").strip()
    if not api_key or not secret:
        raise ValueError("API key and secret are required.")

    order = "DEMO-" + uuid.uuid4().hex[:12]
    converted_at = datetime.now(timezone.utc).replace(microsecond=0)
    timestamp = int(time.time())
    canonical = f"{click}|{order}|{args.amount}|VND|success|{timestamp}"
    payload = {
        "clickId": click,
        "orderId": order,
        "orderAmount": args.amount,
        "currency": "VND",
        "status": "success",
        "convertedAt": converted_at.isoformat(),
        "timestamp": timestamp,
        "signature": hmac.new(secret.encode(), canonical.encode(), hashlib.sha256).hexdigest(),
        "metadataJson": None,
    }
    request = Request(
        f"{ORIGIN}/postback/api/v1/postbacks/{quote(campaign, safe='')}",
        data=json.dumps(payload).encode(),
        headers={"Content-Type": "application/json", "X-Api-Key": api_key},
        method="POST",
    )
    print(f"Order ID: {order}")
    try:
        with urlopen(request, timeout=30) as response:
            result = json.load(response)
    except HTTPError as error:
        try:
            detail = json.load(error)
            print(f"HTTP {error.code}: {detail.get('errorCode')} - {detail.get('message')}")
        except (ValueError, OSError):
            print(f"HTTP {error.code}")
        return 1
    except (URLError, TimeoutError) as error:
        print(f"Connection failed: {error}. Check the order ID in the web before retrying.")
        return 1

    data = result.get("data") or {}
    if not result.get("success") or not data.get("accepted"):
        print(f"Postback rejected: {result.get('errorCode') or data.get('code')}")
        return 1

    print(f"Accepted conversion: {data.get('conversionId')}")
    path = OUTPUT_DIR / f"{order}.xlsx"
    write_workbook(path, [
        (order, "Pending", args.amount, "VND", converted_at.strftime("%Y-%m-%d %H:%M:%S")),
    ])
    print(f"Reconciliation Excel: {path}")
    print(f"Reconciliation date (UTC): {converted_at.date()}")
    print("Upload the Excel with the default import profile before changing conversion status.")
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except ValueError as error:
        raise SystemExit(str(error)) from None
