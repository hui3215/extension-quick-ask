#!/usr/bin/env python3
"""Validate catalog/models.yaml syntax, JSON Schema compliance, and semantic invariants."""

import json
import re
import sys
from pathlib import Path

import jsonschema
import yaml


def main() -> int:
    root = Path(__file__).resolve().parent
    yaml_path = root / "models.yaml"
    schema_path = root / "models.schema.json"

    raw_bytes = yaml_path.read_bytes()
    if len(raw_bytes) > 512 * 1024:
        print(f"ERROR: {yaml_path} exceeds 512 KB limit ({len(raw_bytes)} bytes).", file=sys.stderr)
        return 1

    data = yaml.safe_load(raw_bytes.decode("utf-8"))
    schema = json.loads(schema_path.read_text(encoding="utf-8"))

    validator = jsonschema.Draft202012Validator(schema)
    errors = sorted(validator.iter_errors(data), key=lambda e: list(e.path))
    if errors:
        for err in errors:
            loc = ".".join(str(p) for p in err.path) or "<root>"
            print(f"SCHEMA ERROR at {loc}: {err.message}", file=sys.stderr)
        return 1

    # Semantic checks
    seen_providers: set[str] = set()
    for prov in data["providers"]:
        pid = prov["id"].lower()
        if pid in seen_providers:
            print(f"SEMANTIC ERROR: duplicate provider id '{pid}'", file=sys.stderr)
            return 1
        seen_providers.add(pid)

        model_ids: set[str] = set()
        for model in prov["models"]:
            mid = model["id"].lower()
            if mid in model_ids:
                print(f"SEMANTIC ERROR: duplicate model id '{model['id']}' in provider '{pid}'", file=sys.stderr)
                return 1
            model_ids.add(mid)

            max_out = model.get("maxOutputTokens")
            if max_out is not None and max_out > model["contextWindow"]:
                print(f"SEMANTIC ERROR: model '{model['id']}' maxOutputTokens ({max_out}) > contextWindow ({model['contextWindow']})", file=sys.stderr)
                return 1

            reasoning = model.get("reasoning")
            if reasoning is not None and reasoning["defaultLevel"] not in reasoning["levels"]:
                print(f"SEMANTIC ERROR: model '{model['id']}' defaultLevel '{reasoning['defaultLevel']}' not in levels {reasoning['levels']}", file=sys.stderr)
                return 1

        if prov["defaultModel"].lower() not in model_ids:
            print(f"SEMANTIC ERROR: provider '{pid}' defaultModel '{prov['defaultModel']}' not found in models", file=sys.stderr)
            return 1

        for rec in prov["recommendedModels"]:
            if rec.lower() not in model_ids:
                print(f"SEMANTIC ERROR: provider '{pid}' recommendedModel '{rec}' not found in models", file=sys.stderr)
                return 1

    seen_presets: set[str] = set()
    for preset in data["customPresets"]:
        preset_id = preset["presetId"].lower()
        if preset_id in seen_presets:
            print(f"SEMANTIC ERROR: duplicate custom preset '{preset_id}'", file=sys.stderr)
            return 1
        seen_presets.add(preset_id)

    for rule in data["inferenceRules"]:
        if rule["matchType"] == "regex":
            try:
                re.compile(rule["pattern"], re.IGNORECASE)
            except re.error as exc:
                print(f"SEMANTIC ERROR: invalid regex in rule '{rule['name']}': {exc}", file=sys.stderr)
                return 1

    print(
        f"OK: catalog/models.yaml valid (schemaVersion={data['schemaVersion']}, "
        f"catalogVersion={data['catalogVersion']}, providers={len(data['providers'])}, "
        f"customPresets={len(data['customPresets'])}, rules={len(data['inferenceRules'])})"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
