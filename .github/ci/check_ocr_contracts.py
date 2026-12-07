"""Check the versioned OCR resolutions and commands with the published JSON schemas."""
import json
from pathlib import Path
from jsonschema import Draft202012Validator

worker = Path(__file__).resolve().parents[2] / "content-worker"
def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))

for name in ("content-input.v5", "ocr-human-resolution-bundle.v1", "learning-bundle.v3", "ocr-human-resolution-command.v1"):
    Draft202012Validator.check_schema(read(worker / "schemas" / (name + ".schema.json")))
validator = Draft202012Validator(read(worker / "schemas/ocr-human-resolution-command.v1.schema.json"))
examples = worker / "fixtures/ocr-human-resolution-v1/commands"
for suffix, expected in (("valid", True), ("invalid", False)):
    fixtures = list(examples.glob("*." + suffix + ".json"))
    if not fixtures:
        raise ValueError("Missing " + suffix + " OCR examples")
    for fixture in fixtures:
        if validator.is_valid(read(fixture)) != expected:
            raise ValueError("Unexpected OCR schema result for " + fixture.name)
print("Checked OCR schemas and positive and negative command examples.")
