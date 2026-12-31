"""Build the unsigned Apple Shortcut for CodeBridge.

The iPhone-side shortcut expects the incoming SMS to be passed in as Shortcut
Input (from a Shortcuts "Message" personal automation). It POSTs

    {"text": <Shortcut Input>, "token": <the "Token" Text action>}

to the CodeBridge address. The address and token are import questions so the
signed template contains no secrets.
"""

from __future__ import annotations

import plistlib
import sys
import uuid
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SHORTCUT_DIR = ROOT / "shortcut"
UNSIGNED = SHORTCUT_DIR / "验证码桥.unsigned.plist"
SHORTCUT_NAME = "验证码桥发码"
TOKEN_ACTION_INDEX = 0
REQUEST_ACTION_INDEX = 1


def token_string(value: str) -> dict:
    return {
        "WFSerializationType": "WFTextTokenString",
        "Value": {"string": value, "attachmentsByRange": {}},
    }


def token_string_with_attachment(value: str, attachment: dict) -> dict:
    return {
        "WFSerializationType": "WFTextTokenString",
        "Value": {
            "string": value,
            "attachmentsByRange": {"{0, 1}": attachment},
        },
    }


def dictionary(items: list[dict]) -> dict:
    return {
        "WFSerializationType": "WFDictionaryFieldValue",
        "Value": {"WFDictionaryFieldValueItems": items},
    }


def dictionary_item(key: str, value: dict, item_type: int = 0) -> dict:
    return {"WFKey": token_string(key), "WFItemType": item_type, "WFValue": value}


def build_shortcut() -> dict:
    token_uuid = str(uuid.uuid4()).upper()
    request_uuid = str(uuid.uuid4()).upper()

    token_action = {
        "WFWorkflowActionIdentifier": "is.workflow.actions.gettext",
        "WFWorkflowActionParameters": {
            "UUID": token_uuid,
            "WFTextActionText": "",
        },
    }

    request_action = {
        "WFWorkflowActionIdentifier": "is.workflow.actions.downloadurl",
        "WFWorkflowActionParameters": {
            "UUID": request_uuid,
            "WFURL": "",
            "WFHTTPMethod": "POST",
            "ShowHeaders": 1,
            "WFHTTPHeaders": dictionary([
                dictionary_item("Content-Type", token_string("application/json")),
            ]),
            "WFHTTPBodyType": "JSON",
            "WFJSONValues": dictionary([
                dictionary_item(
                    "text",
                    token_string_with_attachment(
                        "\ufffc",
                        {
                            "Type": "ExtensionInput",
                            "Aggrandizements": [
                                {
                                    "Type": "WFCoercionVariableAggrandizement",
                                    "CoercionItemClass": "WFStringContentItem",
                                }
                            ],
                        },
                    ),
                ),
                dictionary_item(
                    "token",
                    token_string_with_attachment(
                        "\ufffc",
                        {
                            "Type": "ActionOutput",
                            "OutputUUID": token_uuid,
                            "OutputName": "Text",
                            "Aggrandizements": [],
                        },
                    ),
                ),
            ]),
        },
    }

    return {
        "WFWorkflowActions": [token_action, request_action],
        "WFWorkflowClientVersion": "4018.0.4",
        "WFWorkflowMinimumClientVersion": 900,
        "WFWorkflowMinimumClientVersionString": "900",
        "WFWorkflowIcon": {
            "WFWorkflowIconStartColor": 463140863,  # Shortcuts blue
            "WFWorkflowIconGlyphNumber": 61440,
        },
        "WFWorkflowTypes": [],
        "WFQuickActionSurfaces": [],
        "WFWorkflowInputContentItemClasses": [
            "WFStringContentItem",
            "WFMessageContentItem",
        ],
        "WFWorkflowOutputContentItemClasses": [],
        "WFWorkflowImportQuestions": [
            {
                "ActionIndex": REQUEST_ACTION_INDEX,
                "Category": "Parameter",
                "DefaultValue": "",
                "ParameterKey": "WFURL",
                "Text": "粘贴电脑窗口里的「地址」（点“地址”右侧的复制）",
            },
            {
                "ActionIndex": TOKEN_ACTION_INDEX,
                "Category": "Parameter",
                "DefaultValue": "",
                "ParameterKey": "WFTextActionText",
                "Text": "粘贴电脑窗口里的「令牌」（点“令牌”右侧的复制）",
            },
        ],
        "WFWorkflowHasShortcutInputVariables": True,
        "WFWorkflowHasOutputFallback": False,
        "WFWorkflowName": SHORTCUT_NAME,
    }


def main() -> int:
    SHORTCUT_DIR.mkdir(parents=True, exist_ok=True)
    data = build_shortcut()
    with UNSIGNED.open("wb") as handle:
        plistlib.dump(data, handle, fmt=plistlib.FMT_BINARY, sort_keys=False)
    print(f"wrote {UNSIGNED}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
