"""Build the offline Swedish-English sense hints from a Kaikki Swedish JSONL dump."""
import gzip
import json
import sys
from pathlib import Path


def build(source, destination):
    entries = {}
    definite = set()
    possessive = set()
    nominative = set()
    function_words = set()
    with source.open(encoding="utf-8") as lines:
        for line in lines:
            record = json.loads(line)
            lemma = record["word"]
            compound = 2 <= len(lemma.split()) <= 4
            if not compound and record["pos"] in {"pron", "det", "prep", "conj"}:
                function_words.add(lemma.lower())
            if not compound and record["pos"] != "noun":
                continue
            senses = []
            family_member = False
            for sense in record.get("senses", []):
                if {"form-of", "alternative", "obsolete", "archaic"}.intersection(sense.get("tags", [])):
                    continue
                gloss = " ".join((sense.get("glosses") or [""])[-1].split())
                if gloss and len(gloss) <= 165 and gloss not in senses:
                    senses.append(gloss)
                    if any(c["name"].lower().endswith("family members") for c in sense.get("categories", [])):
                        family_member = True
            if not senses or (not compound and len(senses) < 2 and not family_member):
                continue
            forms = {lemma}
            nominative.add(lemma.lower())
            for form in record.get("forms", []):
                if {"table-tags", "inflection-template", "class", "romanization"}.intersection(form.get("tags", [])):
                    continue
                forms.add(form["form"])
                if record["pos"] == "noun" and "definite" in form.get("tags", []):
                    definite.add(form["form"].lower())
                if record["pos"] == "noun" and "genitive" in form.get("tags", []):
                    possessive.add(form["form"].lower())
                if "nominative" in form.get("tags", []):
                    nominative.add(form["form"].lower())
            for form in forms:
                words = form.split()
                if len(words) != len(lemma.split()) or not all(word.isalpha() for word in words):
                    continue
                choices = entries.setdefault(form.lower(), [])
                for gloss in senses[:3]:
                    if gloss not in choices:
                        choices.append(gloss)
    destination.parent.mkdir(parents=True, exist_ok=True)
    with destination.open("wb") as file, gzip.GzipFile(fileobj=file, mode="wb", mtime=0) as zipped:
        for form, senses in sorted(entries.items()):
            if form in function_words:
                continue
            sense = senses[0]
            if form in possessive and form not in nominative:
                sense += " (possessive form)"
            zipped.write(f"{form}\t{int(form in definite)}\t{sense}\n".encode())


if __name__ == "__main__":
    build(Path(sys.argv[1]), Path(sys.argv[2]))
