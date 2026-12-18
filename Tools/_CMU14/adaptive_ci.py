#!/usr/bin/env python3
"""Order the full test suite using history and collect fresh execution evidence."""

import argparse
from collections import defaultdict, deque
import html
import json
import math
import os
from pathlib import Path
import re
import signal
import subprocess
import sys
import time
from types import SimpleNamespace

from ci import run_tests, write_summary
from ci_selection import CS_NONCODE, TEST_ROOTS, may_select, complement

SCHEMA = 1
SHA = re.compile(r"^[0-9a-f]{40}$")
FIXTURE = re.compile(r"^[A-Za-z_][\w]*(?:\.[A-Za-z_][\w]*)+$", re.ASCII)
TOKEN = re.compile(r"[A-Za-z_][A-Za-z_0-9]*")
RESOURCE_TOKEN = re.compile(r"[A-Za-z_][\w.-]*")
PART = re.compile(r"^(.+)_\d+$")
# The bare group name is the implicit first piece, so explicit parts number from 2.
FIRST_PART = 2
# Split measured long groups near the target, leaving room for runtime drift.
LANE_BUDGET = 20 * 60
LANE_WIGGLE = 5 * 60
LANE_LIMIT = 30 * 60
# A split piece this short costs more in setup and runner slots than it saves.
MIN_SPLIT_SECONDS = 10 * 60
ACCOUNT_SLOTS = 20
POOL_RUN_LIMIT = 8  # CMU14: match the workflow's per-run gameplay limit.


def load_json(path, default=None):
    try:
        if Path(path).stat().st_size > 20_000_000:
            return default
        return json.loads(Path(path).read_text(encoding="utf-8"))
    except (OSError, ValueError):
        return default


def save_json(path, value):
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(value, separators=(",", ":")), encoding="utf-8")


def git(*args):
    return subprocess.check_output(["git", *args], timeout=90).decode("utf-8")


def history_inputs(state):
    provenance = load_json(state / "provenance.json", {})
    result = {}
    # CMU14: one downloaded run may be both latest and baseline, or also trusted.
    # Validate the metadata independently for each role even when the file is shared.
    sources = {}
    for kind in ("latest", "baseline", "trusted"):
        meta = provenance.get(kind, {}) if isinstance(provenance, dict) else {}
        if not isinstance(meta, dict) or not isinstance(meta.get("id"), int):
            continue
        source = sources.setdefault(meta["id"], kind)
        data = load_json(state / "imports" / source / "history.json", {})
        if not isinstance(data, dict):
            continue
        if (data.get("schema") != SCHEMA or data.get("run_id") != str(meta.get("id"))
                or data.get("head_sha") != meta.get("head_sha")
                or not SHA.fullmatch(str(data.get("source_sha", "")))
                or not isinstance(data.get("records"), dict)):
            continue
        # Provenance is supplied independently by the GitHub API picker, never
        # taken from a downloaded artifact's claim about its own trust.
        if kind == "trusted" and not (
            meta.get("event") == "push" and meta.get("conclusion") == "success"
            and meta.get("head_branch") == provenance.get("default_branch")
            and meta.get("head_repository") == provenance.get("repository")
            and data["source_sha"] == meta.get("head_sha")
        ):
            continue
        if kind in ("baseline", "trusted") and data.get("complete") is not True:
            continue
        cleaned = {}
        for name, record in data["records"].items():
            if not isinstance(record, dict):
                continue
            record = dict(record)
            record["cases"] = record.get("cases") if isinstance(record.get("cases"), list) else []
            cleaned[name] = record
        data["records"] = cleaned
        data["url"] = meta.get("html_url", "")
        result[kind] = data
    return result


def baseline_changes(source, root=Path(".")):
    """Compare complete trees, including base changes and earlier failed commits."""
    if not SHA.fullmatch(source):
        raise ValueError("Invalid baseline commit")
    try:
        subprocess.run(["git", "cat-file", "-e", source + "^{commit}"], cwd=root,
                       check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    except subprocess.CalledProcessError:
        subprocess.run(["git", "fetch", "--no-tags", "--depth=1", "origin", source], cwd=root,
                       check=True, timeout=90, stdout=subprocess.DEVNULL)
    changed = subprocess.check_output(["git", "diff", "--name-only", "-z", "--no-renames", source, "HEAD"],
                                      cwd=root, timeout=30).decode("utf-8")
    return [path for path in changed.split("\0") if path]


def dependency_priority(files, changed):
    """Conservative lexical reverse graph: types, event types, and prototype IDs.

    A system's subscribed components also reach tests which exercise it through
    events or spawned prototypes without naming the system itself.
    """
    symbols = defaultdict(set)
    definitions = defaultdict(set)
    fixtures = defaultdict(set)
    handlers = {}
    tokens = {}
    type_names = defaultdict(set)
    imports = {}
    global_imports = defaultdict(set)
    qualified = {}
    def project(path):
        parts = path.split("/")
        return "Content." + parts[1] if parts[0] == "Content.CMU" else parts[0]
    # A component change affects prototypes that use it, not unrelated entities
    # that happen to be declared in the same YAML file.
    nodes = {}
    changed = set(changed)
    for path, text in files.items():
        if path.endswith(".cs"):
            nodes[path] = text
            continue
        documents = re.split(r"(?m)(?=^-[ ]+(?:type|id):)", text)
        for index, document in enumerate(documents):
            node = f"{path}#{index}"
            nodes[node] = document
            if path in changed:
                changed.add(node)
    for path, text in nodes.items():
        if path.endswith(".cs"):
            literals = []
            def strip_noncode(match):
                value = match[0]
                if not value.startswith(("//", "/*")):
                    literals.append(value)
                return " "
            code = CS_NONCODE.sub(strip_noncode, text)
            names = set(re.findall(r"\b(?:class|struct|interface|enum|record(?:\s+(?:class|struct))?)\s+(\w+)", code))
            ns = re.search(r"\bnamespace\s+([\w.]+)", code)
            namespace = ns[1] if ns else ""
            if namespace and path.startswith(("Content.Tests/", "Content.IntegrationTests/",
                                               "Content.CMU/Tests/", "Content.CMU/IntegrationTests/")):
                fixtures[path] = {namespace + "." + name for name in names}
            usings = set(re.findall(r"\busing\s+(?:static\s+)?([\w.]+)\s*;", code))
            for i in range(len(namespace.split("."))):
                usings.add(".".join(namespace.split(".")[:i+1]))
            imports[path] = usings | {""}
            global_imports[project(path)].update(re.findall(r"\bglobal\s+using\s+([\w.]+)\s*;", code))
            for name in names:
                type_names[name].add((namespace, "type:" + (namespace + "." if namespace else "") + name))
            # Extension calls name the method, not its declaring class. Resolve
            # them through namespace imports (or a using-static class import).
            extensions = set()
            for method in re.findall(r"\b(\w+)\s*(?:<[^();{}]+>)?\s*\(\s*(?:\[[^\]]+\]\s*)*this\s+", code):
                symbol = "extension:" + (namespace + "." if namespace else "") + method
                extensions.add(symbol)
                type_names[method].add((namespace, symbol))
                for owner in names:
                    type_names[method].add(((namespace + "." if namespace else "") + owner, symbol))
            owned = set(re.findall(r"\bSubscribeLocalEvent<\s*(\w+Component)\s*,", code))
            handlers[path] = owned
            # YAML registers components without the Component suffix.
            aliases = {"component:" + name[:-9] for name in names if name.endswith("Component")}
            aliases.update("component:" + name for name in re.findall(r'\[Prototype\("([\w]+)"', text))
            names = {"type:" + (namespace + "." if namespace else "") + name for name in names} | aliases | extensions
            tokens[path] = set(TOKEN.findall(code))
            resources = set()
            for literal in literals:
                resources.update(RESOURCE_TOKEN.findall(literal))
                tokens[path].update(TOKEN.findall(literal))
            qualified[path] = set(RESOURCE_TOKEN.findall(code)) | resources
            tokens[path].update(kind + name for name in resources for kind in ("prototype:", "component:"))
        else:
            # Nested id fields are references (e.g. crate contents), not declarations.
            names = {"prototype:" + name for name in re.findall(
                r"^(?:  |-[ ]+)id:[ ]*[\"']?([A-Za-z_][\w.-]*)", text, re.M)}
            values = set(RESOURCE_TOKEN.findall(text))
            tokens[path] = values | {kind + name for name in values for kind in ("component:", "prototype:")}
        definitions[path] = names
        for name in names:
            symbols[name].add(path)
    readers = defaultdict(set)
    known_symbols = set(symbols)
    for path, names in tokens.items():
        for name in names & known_symbols:
            readers[name].add(path)
        visible = imports.get(path, set()) | global_imports[project(path)]
        for name in names & type_names.keys():
            for namespace, symbol in type_names[name]:
                if not path.endswith(".cs") or namespace in visible:
                    readers[symbol].add(path)
        # Fully qualified names and using aliases do not require a namespace import.
        for token in qualified.get(path, ()):
            while "." in token:
                if "type:" + token in known_symbols:
                    readers["type:" + token].add(path)
                token = token.rsplit(".", 1)[0]
    affected = set(changed)
    pending = deque(changed)
    # Components handled by a system connect its behavior to dynamically spawned
    # fixtures, including when a shared dependency reaches that system indirectly.
    # Attach these edges to the declared type so partial files share the fan-out.
    handled = defaultdict(set)
    for path, owned in handlers.items():
        visible = imports[path] | global_imports[project(path)]
        owned_symbols = {symbol for name in owned for namespace, symbol in type_names[name] if namespace in visible}
        owned_symbols.update("component:" + name[:-9] for name in owned)
        for declared in definitions[path]:
            handled[declared].update(owned_symbols)
    while pending:
        path = pending.popleft()
        # A consuming test is an endpoint, not a new production change. Its local
        # fixtures/prototypes must not pull unrelated consumers into the closure.
        if path not in changed and fixtures[path] and re.search(r"\[(?:Test|TestCase|TestCaseSource)\b", nodes[path]):
            continue
        propagated = definitions[path] | {owned for declared in definitions[path] for owned in handled[declared]}
        for symbol in propagated:
            for dependent in readers[symbol] - affected:
                affected.add(dependent)
                pending.append(dependent)
    return sorted({fixture for path in affected for fixture in fixtures[path] if FIXTURE.fullmatch(fixture)})


def source_graph_inputs(changed):
    # Read bounded blobs from the tested Git tree in one process. This avoids
    # thousands of working-tree opens and cannot follow resource junctions.
    entries = []
    for entry in git("ls-tree", "-rlz", "HEAD").split("\0"):
        if not entry:
            continue
        meta, path = entry.split("\t", 1)
        mode, kind, oid, size = meta.split()
        source = path.startswith("Content.") and path.endswith(".cs")
        prototype = path.startswith(("Resources/Prototypes/", "Content.CMU/Resources/Prototypes/")) and path.endswith((".yml", ".yaml"))
        if kind != "blob" or not (source or prototype):
            continue
        entries.append((path, oid, int(size)))
    def priority(entry):
        path = entry[0]
        return (0 if path in changed else 1 if "/Tests/" in path or "/IntegrationTests/" in path
                or path.startswith(("Content.Tests/", "Content.IntegrationTests/")) else 2, path)
    chosen, size = [], 0
    for entry in sorted(entries, key=priority):
        if size + entry[2] > 256_000_000:
            break
        chosen.append(entry)
        size += entry[2]
    request = "".join(oid + "\n" for _, oid, _ in chosen).encode()
    output = subprocess.run(["git", "cat-file", "--batch"], input=request, capture_output=True,
                            check=True, timeout=60).stdout
    files, offset = {}, 0
    for path, oid, size in chosen:
        end = output.index(b"\n", offset)
        header = output[offset:end].decode().split()
        if header != [oid, "blob", str(size)]:
            raise ValueError("Git blob response does not match the requested source")
        offset = end + 1
        files[path] = output[offset:offset + size].decode("utf-8", errors="replace")
        offset += size + 1
    return files, len(chosen) < len(entries)


def runtime_settings(name):
    # Two test workers share one GC heap on a 15 GiB hosted runner. Lanes with a large
    # working set thrash it, the agent starves, and step timeouts never fire. Every freeze
    # so far was a two-worker lane, including ones that had passed twice before. One worker
    # finished the same suites faster or within the makespan set by gameplay_serial.
    # The 20m hang covers a slow first test on a single worker.
    return 1, "20m"


def priority_fixtures(record, affected, failures=()):
    failed, durations = list(failures), defaultdict(float)
    for case in record.get("cases", []):
        if not isinstance(case, dict) or not isinstance(case.get("fixture"), str):
            continue
        fixture = case["fixture"]
        if not FIXTURE.fullmatch(fixture):
            continue
        if case.get("outcome") not in ("Passed", "NotExecuted"):
            failed.append(fixture)
        seconds = case.get("seconds")
        if isinstance(seconds, (int, float)) and math.isfinite(seconds) and seconds >= 0:
            durations[fixture] += seconds
    result = list(dict.fromkeys(failed))[:8]
    # CMU14: a broad dependency hint would launch two test hosts in nearly every
    # group. Only pay that startup cost for narrow changes or known failures.
    relevant = set(affected) & durations.keys()
    if len(relevant) > 8 or (len(relevant) > 2 and len(relevant) * 2 > len(durations)):
        return result
    elapsed = record.get("seconds", 0)
    budget = elapsed * 0.25 if isinstance(elapsed, (int, float)) and math.isfinite(elapsed) else 0
    for fixture in sorted(relevant, key=lambda f: (durations[f], f)):
        if fixture not in result and len(result) < 8 and durations[fixture] <= budget:
            result.append(fixture)
            budget -= durations[fixture]
    return result


def integration_fixtures(files):
    """Read fixture names from declarations in both compiled source trees."""
    fixtures = set()
    for path, text in files.items():
        if not path.startswith(TEST_ROOTS) or not path.endswith(".cs"):
            continue
        code = CS_NONCODE.sub(" ", text)
        namespace = re.search(r"\bnamespace\s+([\w.]+)", code)
        if not namespace:
            continue
        scopes = []
        pending_class = None
        tokens = re.finditer(r"\bclass\s+(\w+)|([{};])|\[\s*(?:Test|TestCase|TestCaseSource)\b", code)
        for token in tokens:
            if token[1]:
                pending_class = token[1]
            elif token[2] == "{":
                scopes.append(pending_class)
                pending_class = None
            elif token[2] == "}":
                if scopes:
                    scopes.pop()
            elif token[2] == ";":
                pending_class = None
            else:
                classes = [scope for scope in scopes if scope]
                if classes:
                    fixtures.add(namespace[1] + "." + ".".join(classes))
    return fixtures


def parent_group(name):
    match = PART.fullmatch(name)
    return match[1] if match else name


def group_seconds(records, name, partial_records=None):
    """Recorded wall time of a group plus the numbered parts an earlier plan split it into."""
    pattern = re.compile(re.escape(name) + r"(?:_\d+)?$")
    times = {key: record["seconds"] for key, record in records.items() if isinstance(record, dict)
             and pattern.fullmatch(key) and isinstance(record.get("seconds"), (int, float))
             and math.isfinite(record["seconds"])}
    for key, record in (partial_records or {}).items():
        if pattern.fullmatch(key):
            measured = max(timeout_floor(record), finished_seconds(record))
            if measured:
                times[key] = max(times.get(key, 0), measured)
    return sum(times.values())


def timeout_floor(record):
    if not isinstance(record, dict) or (record.get("status") != 124 and record.get("timed_out") is not True):
        return 0
    elapsed = wall_seconds(record)
    return max(LANE_BUDGET, elapsed) if elapsed else 0


def wall_seconds(record):
    seconds = record.get("seconds") if isinstance(record, dict) else None
    return seconds if isinstance(seconds, (int, float)) and math.isfinite(seconds) and seconds > 0 else 0


def finished_seconds(record):
    """Full group timing from an otherwise incomplete run."""
    return wall_seconds(record) if isinstance(record, dict) and record.get("valid") is True and record.get("status") == 0 else 0


def recorded_seconds(records, name, selection, partial_records=None):
    """Wall time a split piece takes, from what its last runs say.

    Per-test durations leave out the pool work between tests, so they hand a group's wall time
    to the wrong piece. A record counts while the piece still runs at least half the fixtures
    that run timed; below that it describes another membership. A piece the latest run had to
    cut was misplanned, so its time is a floor, not a measure. Give it at least the lane budget
    or the elapsed time of the cut run, whichever is longer. A piece that finished in a red run
    counts like a green record's time, and the larger of the two stands.
    """
    def matching_seconds(record):
        seconds = wall_seconds(record)
        if not seconds:
            return 0
        timed = {case.get("fixture") for case in record.get("cases", []) if isinstance(case, dict)}
        timed = {fixture for fixture in timed if isinstance(fixture, str) and FIXTURE.fullmatch(fixture)}
        kept = sum(may_select(selection, fixture) for fixture in timed)
        return seconds if kept * 2 >= len(timed) else 0

    partial = (partial_records or {}).get(name)
    return max(timeout_floor(partial), matching_seconds(records.get(name)),
               matching_seconds(partial) if finished_seconds(partial) else 0)


def split_heavy(shards, records, current_fixtures=None, partial_records=None):
    """Split long groups at fixture boundaries, with a minimum for known slow groups.

    Every part runs. Configured groups balance current fixtures even without history.
    Other groups split recorded fixtures in name order. The parent keeps everything
    outside the explicit parts so new and undiscovered fixtures still run.
    """
    result = []
    for shard in shards:
        name = shard["name"]
        total = max(group_seconds(records, name, partial_records), shard["seconds"])
        fixtures = defaultdict(float)
        for source in (records, partial_records or {}):
            observed = defaultdict(float)
            for key, record in source.items():
                if not isinstance(record, dict) or parent_group(key) != name:
                    continue
                for case in record.get("cases", []):
                    fixture = case.get("fixture") if isinstance(case, dict) else None
                    if not isinstance(fixture, str) or not FIXTURE.fullmatch(fixture):
                        continue
                    if current_fixtures is not None and (fixture not in current_fixtures
                                                         or not may_select(shard["filter"], fixture)):
                        continue
                    seconds = case.get("seconds")
                    if isinstance(seconds, (int, float)) and math.isfinite(seconds) and seconds > 0:
                        observed[fixture] += seconds
            for fixture, seconds in observed.items():
                fixtures.setdefault(fixture, seconds)
        fixture_seconds = sum(fixtures.values())
        min_parts = shard.get("min_parts", 1)
        candidates = fixtures.keys() if current_fixtures is None else current_fixtures
        members = ({fixture for fixture in candidates if may_select(shard["filter"], fixture)}
                   if min_parts > 1 and shard["filter"] else set())
        measured_parts, measured_partial = records, partial_records or {}
        forced_split = len(members) >= 2
        if forced_split:
            first_part = f"{name}_{FIRST_PART}"
            measured_parts = records if first_part in records else {}
            if first_part not in measured_partial and not measured_parts:
                measured_partial = {}
                total = max(total, LANE_LIMIT)
            estimated_parts = math.ceil(total / LANE_BUDGET) if total > LANE_BUDGET + LANE_WIGGLE else 1
            count = min(len(members), max(min_parts, estimated_parts))
            default_weight = fixture_seconds / len(fixtures) if fixtures else 1
            weights = {fixture: fixtures.get(fixture, default_weight) for fixture in members}
            scale = total / sum(weights.values())
            ranges = [[] for _ in range(count)]
            loads = [0.0] * count
            for fixture in sorted(members, key=lambda fixture: (-weights[fixture], fixture)):
                index = min(range(count), key=loads.__getitem__)
                ranges[index].append(fixture)
                loads[index] += weights[fixture]
            ranges = [(sorted(part), weight * scale) for part, weight in zip(ranges, loads)]
        elif (not shard["filter"] or total <= LANE_BUDGET + LANE_WIGGLE
              or len(fixtures) < 2 or not fixture_seconds):
            result.append(shard)
            continue
        else:
            scale = total / fixture_seconds
            ranges, part, seconds = [], [], 0.0
            for fixture in sorted(fixtures):
                estimate = fixtures[fixture] * scale
                if part and seconds + estimate > LANE_BUDGET:
                    ranges.append((part, seconds))
                    part, seconds = [], 0.0
                part.append(fixture)
                seconds += estimate
            ranges.append((part, seconds))
        _, seconds = ranges.pop()
        priority, claimed = shard["priority"], set()
        pieces = []
        for number, (fixtures_in_part, estimate) in enumerate(ranges, FIRST_PART):
            claimed.update(fixtures_in_part)
            part = f"{name}_{number}"
            selection = f"({shard['filter']}) & (" + " | ".join("FullyQualifiedName~" + f + "." for f in fixtures_in_part) + ")"
            pieces.append(dict(shard, name=part, seconds=max(30, recorded_seconds(measured_parts, part, selection, measured_partial) or estimate),
                               cold=False, filter=selection,
                               priority=[f for f in priority if f in fixtures_in_part]))
        selection = f"({shard['filter']}) & " + " & ".join("FullyQualifiedName!~" + f + "." for f in sorted(claimed))
        # A parent timing can describe the unsplit group until we have part history.
        known_parts = all(f"{name}_{number}" in measured_parts for number in range(FIRST_PART, len(ranges) + FIRST_PART))
        parent_time = (recorded_seconds(measured_parts, name, selection, measured_partial) if known_parts
                       else timeout_floor(measured_partial.get(name)))
        floor = LANE_BUDGET if shard.get("cold") and not forced_split else 30
        pieces.append(dict(shard, seconds=max(floor, parent_time or seconds),
                           filter=selection,
                           priority=[f for f in priority if f not in claimed]))
        while len(pieces) > 1:
            first, second = sorted(range(len(pieces)), key=lambda index: pieces[index]["seconds"])[:2]
            combined = pieces[first]["seconds"] + pieces[second]["seconds"]
            if pieces[first]["seconds"] >= MIN_SPLIT_SECONDS or combined > LANE_BUDGET + LANE_WIGGLE:
                break
            left, right = sorted((first, second))
            earlier, later = pieces[left], pieces[right]
            del pieces[left]
            later["seconds"] = combined
            later["filter"] = f"({earlier['filter']}) | ({later['filter']})"
            selected = set(earlier["priority"]) | set(later["priority"])
            later["priority"] = [fixture for fixture in priority if fixture in selected]
        if len(pieces) == 1:
            pieces[0] = dict(shard, seconds=pieces[0]["seconds"])
        if pieces[-1]["name"] != name:
            raise ValueError(f"Parent of {name} must stay last; parts renumber onto pieces[:-1]")
        for index, piece in enumerate(pieces[:-1], FIRST_PART):
            piece["name"] = f"{name}_{index}"
        result.extend(pieces)
    return result


def gameplay_lanes(shards):
    """Share setup for short queued groups without reducing the first wave of parallelism."""
    lanes = [[group] for group in shards]
    if len(lanes) <= POOL_RUN_LIMIT:
        return lanes

    def duration(schedule):
        slots = [0] * POOL_RUN_LIMIT
        for lane in schedule:
            slot = slots.index(min(slots))
            slots[slot] += sum(group["seconds"] for group in lane)
        return max(slots)

    split = {parent_group(group["name"]) for group in shards if PART.fullmatch(group["name"])}

    def measured(group):
        return not group["cold"] and group["rank"] != 0 and parent_group(group["name"]) not in split

    # Never serialize a failed or newly numbered group. Keep at least ten minutes
    # of headroom under the 30-minute execution limit for the pair.
    for index in reversed(range(POOL_RUN_LIMIT, len(lanes))):
        extra, = lanes[index]
        if not measured(extra) or extra["seconds"] >= MIN_SPLIT_SECONDS:
            continue
        before = duration(lanes)
        for slot, lane in enumerate(lanes[:POOL_RUN_LIMIT]):
            first = lane[0]
            if len(lane) != 1 or not measured(first) or first["seconds"] + extra["seconds"] > LANE_BUDGET:
                continue
            candidate = lanes[:index] + lanes[index + 1:]
            candidate[slot] = [first, extra]
            if duration(candidate) <= before:
                lanes = candidate
                break
    return lanes


def plan_run(paths, shards):
    names = [shard.get("name", "") for shard in shards]
    if not names or len(names) != len(set(names)) or any(
        not re.fullmatch(r"[a-z][a-z0-9_]*", name) or PART.fullmatch(name)
        or name == "unit"
        for name in names
    ):
        raise ValueError("Gameplay groups need unique safe names; unit and _N suffixes are reserved")
    state = Path(os.environ.get("CMU_CI_STATE", ".ci"))
    histories = history_inputs(state)
    baseline = histories.get("baseline") or histories.get("trusted")
    notes = []
    valid_paths = isinstance(paths, list) and bool(paths) and all(isinstance(p, str) and p for p in paths)
    selected = dict(build=True, unit=True, gameplay=True, reason="Run every unit and gameplay shard.")
    changed = set(paths) if valid_paths else set()
    if baseline:
        try:
            changed.update(baseline_changes(baseline["source_sha"]))
            notes.append(f"Compared all changes since green baseline {baseline['source_sha'][:12]}.")
        except (OSError, ValueError, subprocess.SubprocessError):
            notes.append("Baseline tree unavailable: full suite selected.")
    else:
        notes.append("No green baseline available for priority hints.")
    try:
        source_sha = git("rev-parse", "HEAD").strip()
        tree = git("rev-parse", "HEAD^{tree}").strip()
    except (OSError, subprocess.SubprocessError):
        source_sha, tree = "", ""
    files = {}
    complete_graph = False
    if any(path.startswith("Content.") and path.endswith(".cs")
           or path.startswith(("Resources/Prototypes/", "Content.CMU/Resources/Prototypes/"))
           and path.endswith((".yml", ".yaml")) for path in changed):
        try:
            files, partial = source_graph_inputs(changed)
            complete_graph = not partial
            if partial:
                notes.append("Dependency scan budget reached; partial hints only, full selected suite retained.")
        except (OSError, ValueError, subprocess.SubprocessError):
            notes.append("Dependency graph unavailable; full selected suite retained.")
    impacted = dependency_priority(files, changed)
    notes.append(f"Recursive dependencies reach {len(impacted)} fixtures.")
    if complete_graph:
        current_fixtures = integration_fixtures(files)
    else:
        test_sources = {path.as_posix(): path.read_text(encoding="utf-8", errors="replace")
                        for root in TEST_ROOTS for path in Path(root).rglob("*.cs")
                        if not {"bin", "obj"}.intersection(path.parts)}
        current_fixtures = integration_fixtures(test_sources) if test_sources else None
    records = {}
    partial_records = {}
    latest_failures = defaultdict(list)
    latest_failed_groups = set()
    for kind in ("trusted", "baseline", "latest"):
        history = histories.get(kind, {})
        incoming = history.get("records", {})
        if kind == "latest":
            for name, observation in incoming.items():
                group = parent_group(name)
                latest_failures[group].extend(priority_fixtures(observation, ()))
                if observation.get("status", 0):
                    latest_failed_groups.add(group)
        if history.get("complete") is not True:
            partial_records.update(incoming)
            continue
        parents = {parent_group(name) for name in incoming}
        records = {name: record for name, record in records.items() if parent_group(name) not in parents}
        records.update(incoming)
    for shard in shards:
        name = shard["name"]
        merged_from = shard.pop("merged_from", [])
        if merged_from and not group_seconds(records, name):
            seconds = sum(group_seconds(records, group, partial_records) for group in merged_from)
            if seconds:
                previous = [record for key, record in records.items() if parent_group(key) in merged_from]
                records[name] = dict(seconds=seconds, cases=[case for record in previous for case in record["cases"]])
        historical_failures = [fixture for group in (name, *merged_from) for fixture in latest_failures[group]]
        workers, hang = runtime_settings(name)
        shard.update(workers=workers, hang=hang)
        record = records.get(name, {})
        if not isinstance(record, dict):
            record = {}
        failed = [case.get("fixture", "") for case in record.get("cases", []) if isinstance(case, dict)
                  and case.get("outcome") not in ("Passed", "NotExecuted")]
        # Namespace membership is a priority hint; actual execution intersects the
        # complete original shard expression, including all of its exclusions.
        prefixes = re.findall(r"FullyQualifiedName~([\w.]+)", shard["filter"])
        relevant = [fixture for fixture in impacted if any(prefix in fixture + "." for prefix in prefixes)]
        shard["priority"] = priority_fixtures(record, relevant, historical_failures)
        previously_failed = latest_failed_groups.intersection((name, *merged_from)) or historical_failures
        shard["rank"] = 0 if previously_failed or record.get("status", 0) or failed else 1 if relevant else 2
        seconds = group_seconds(records, name)
        shard["cold"] = seconds <= 0
        if seconds > 0:
            shard["seconds"] = max(30, group_seconds(records, name, partial_records))
        else:
            shard["seconds"] = max(LANE_BUDGET, group_seconds(partial_records, name))
    fallbacks = [shard for shard in shards if shard.pop("include_unlisted", False) or shard["name"] == "tests_unlisted"]
    if len(fallbacks) > 1:
        raise ValueError("Only one gameplay group can include unlisted tests")
    if fallbacks:
        fallback, = fallbacks
        claimed = [shard["filter"] for shard in shards if shard["filter"]]
        unlisted = " & ".join(complement(expression) for expression in claimed)
        named = fallback["filter"]
        fallback["filter"] = f"({named}) | ({unlisted})" if named else unlisted
    # CMU14: apply the nightly exclusion to named and catch-all groups before splitting.
    nightly = Path(__file__).with_name("nightly-filter.txt").read_text(encoding="utf-8").strip()
    regular = complement(nightly)
    for shard in shards:
        if not shard["filter"]:
            raise ValueError(f"Missing test filter for {shard['name']}")
        shard["filter"] = f"({shard['filter']}) & {regular}"
    shards = split_heavy(shards, records, current_fixtures, partial_records)
    parents = sorted({parent_group(shard["name"]) for shard in shards if PART.fullmatch(shard["name"])})
    if parents:
        notes.append("Split gameplay groups by fixture: " + ", ".join(parents) + ".")
    for shard in shards:
        if shard["seconds"] > LANE_LIMIT:
            notes.append(f"{shard['name']} still exceeds the gameplay execution cap with the recorded fixture timings.")
    shards.sort(key=lambda shard: (shard["rank"], -shard["seconds"], shard["name"]))
    unit_record = records.get("unit", {})
    unit_priority = priority_fixtures(unit_record if isinstance(unit_record, dict) else {},
                                     [f for f in impacted if f.startswith(("Content.Tests.", "Content.CMU.Tests."))],
                                     latest_failures["unit"])
    dedicated_pool = os.environ.get("CI_GAMEPLAY_RUNNER") == "cmu-gameplay-14"
    data = dict(schema=SCHEMA, source_sha=source_sha, source_tree=tree,
                head_sha=os.environ.get("CI_HEAD_SHA", source_sha), run_id=os.environ.get("GITHUB_RUN_ID", "local"),
                shards=shards, unit_priority=unit_priority, selected=dict(selected),
                gameplay_admission="pool" if dedicated_pool else "standard", notes=notes)
    # '+' cannot occur in a shard ID. Keep observations and filters separate.
    lanes = ["+".join(group["name"] for group in lane) for lane in gameplay_lanes(shards)]
    selected["matrix"] = {"lane": [
        dict(name=name, index=index, total=len(lanes))
        for index, name in enumerate(lanes, 1)
    ]}
    notes.extend(f"Shared runner: {name}." for name in lanes if "+" in name)
    save_json(state / "plan.json", data)
    selected["reason"] += " " + " ".join(notes)
    write_summary("### Test plan\n\n"
                  f"Unit tests and **{len(shards)} gameplay shards on {len(lanes)} runners**.\n\n"
                  "<details><summary>Shard estimates and scheduling notes</summary>\n\n"
                  "| Gameplay shard | Estimate |\n| --- | ---: |\n" +
                  "".join(f"| `{shard['name']}` | {shard['seconds'] / 60:.1f} min |\n" for shard in shards) +
                  "\n" + "\n".join(f"- {note}" for note in notes) + "\n\n</details>\n")
    return selected


def successful_observation(record, allow_empty):
    if not isinstance(record, dict) or record.get("status") != 0:
        return False
    counts = record.get("counters", {})
    if not isinstance(counts, dict) or any(counts.get(k, 0) for k in ("failed", "error", "timeout", "aborted")):
        return False
    executed = counts.get("executed", 0)
    if record.get("empty") is True:
        return allow_empty and type(executed) is int and executed == 0
    return record.get("valid") is True and type(executed) is int and executed > 0


def execute_group(settings, priority, output, runner=run_tests):
    """At most two invocations: priority then remainder; failed priority stays red."""
    output = Path(output)
    output.mkdir(parents=True, exist_ok=True)
    name = settings["name"]
    priority = [f for f in priority if isinstance(f, str) and FIXTURE.fullmatch(f)][:8]
    positive = " | ".join("FullyQualifiedName~" + f + "." for f in priority)
    negative = " & ".join("FullyQualifiedName!~" + f + "." for f in priority)
    base = settings.get("filter", "")
    selectors = [("priority", f"({base}) & ({positive})" if base else positive)] if priority else []
    selectors.append(("remaining" if priority else "full", base))
    results = []
    priority_executed = False
    remaining_budget = settings["timeout"]
    for phase, selection in selectors:
        if remaining_budget <= 0:
            print(f"::error::{name} / {phase}: execution budget exhausted before launch.", flush=True)
            results.append(dict(status=124))
            break
        if phase == "remaining" and priority_executed:
            selection = f"({base}) & {negative}" if base else negative
        phase_dir = output / f"{name}-{phase}"
        trx, log = phase_dir / "results.trx", phase_dir / "test-output.log"
        command = ["dotnet", "test", settings["assembly"], "--verbosity", "normal",
                   "--logger", "trx;LogFileName=results.trx", "--results-directory", str(phase_dir.resolve())]
        if selection:
            command += ["--filter", selection]
        if settings.get("hang"):
            # DLL-mode dotnet test drops --blame-hang-dump-type and collects a
            # full dump. Pass VSTest's complete option so a hang leaves a minidump.
            command += [f"--Blame:CollectHangDump;TestTimeout={settings['hang']};HangDumpType=mini"]
        command += ["--", "NUnit.ExplicitMode=None", "NUnit.AssemblySelectLimit=10000"]
        if name != "unit":
            command += ["NUnit.MapWarningTo=Failed", f"NUnit.NumberOfTestWorkers={settings['workers']}"]
        allow_empty = name == "tests_unlisted" or phase == "priority" or (phase == "remaining" and priority_executed)
        args = SimpleNamespace(command=command, name=f"{name} / {phase}", log=str(log), trx=str(trx),
                               timeout=remaining_budget, heartbeat=30, allow_empty=allow_empty)
        try:
            status = runner(args)
            record = load_json(log.with_suffix(".json"), {})
            if not isinstance(record, dict):
                record = {}
            if status == 0 and not successful_observation(record, allow_empty):
                print(f"::error::{name} / {phase}: missing or inconsistent phase evidence.", flush=True)
                status = 1
        except (OSError, ValueError) as error:
            print(f"{name}: test process failed to start: {error}", flush=True)
            status, record = 1, {}
        record["status"] = status
        elapsed = record.get("seconds", 0)
        print(f"{name} / {phase}: {elapsed:.1f}s", flush=True)
        results.append(record)
        remaining_budget -= elapsed
        counts = record.get("counters", {})
        if not isinstance(counts, dict):
            counts = record["counters"] = {}
        case_failure = (phase == "priority" and counts.get("outcome") == "failed"
                        and counts.get("failed", 0) > 0
                        and not any(counts.get(k) for k in ("aborted", "error", "timeout")))
        if status and not case_failure:
            break
        priority_executed = phase == "priority" and record.get("counters", {}).get("executed", 0) > 0
    counters = {k: sum(r.get("counters", {}).get(k, 0) for r in results)
                for k in ("total", "executed", "passed", "failed", "notExecuted")}
    status = next((r["status"] for r in results if r["status"]), 0)
    seen = set()
    for record in results:
        identities = {case["id"] for case in record.get("cases", [])
                      if case.get("id") and case.get("outcome") != "NotExecuted"}
        if seen & identities:
            print("::error::Priority and remainder overlapped; the test filter may have been ignored.", flush=True)
            status = status or 1
        seen.update(identities)
    empty = name == "tests_unlisted" and bool(results) and all(r.get("empty") is True for r in results)
    status = status or (0 if counters["executed"] > 0 or empty else 1)
    observation = dict(status=status, valid=status == 0, empty=empty, reused=False, counters=counters,
                       seconds=sum(r.get("seconds", 0) for r in results),
                       timed_out=any(r["status"] == 124 for r in results),
                       cases=[case for r in results for case in r.get("cases", [])])
    offset = 0
    for result in results:
        if result.get("first_failure_seconds") is not None:
            observation["first_failure_seconds"] = offset + result["first_failure_seconds"]
            break
        offset += result.get("seconds", 0)
    save_json(output / f"{name}.json", observation)
    return status


def execute(args):
    state = Path(args.state).resolve()
    plan = load_json(state / "plan.json")
    output = state / "observations"
    if args.unit:
        settings = dict(name="unit", assembly="bin/Content.Tests/Content.Tests.dll", filter="", timeout=720)
        return execute_group(settings, plan["unit_priority"], output)

    deadline = os.environ.get("CI_LANE_DEADLINE")
    if deadline is not None and float(deadline) - time.time() < LANE_LIMIT:
        print("::error::Gameplay setup overran before tests started.", flush=True)
        return 1

    groups = {shard["name"]: shard for shard in plan["shards"]}
    os.chdir("bin/Content.IntegrationTests")
    end = time.monotonic() + LANE_LIMIT
    failed = 0
    for name in args.lane.split("+"):
        group = groups[name]
        if not group["filter"]:
            raise ValueError("An empty gameplay filter would run the entire assembly")
        remaining = math.ceil(end - time.monotonic())
        if remaining <= 0:
            print(f"::error::{name}: execution budget exhausted before launch.", flush=True)
            return 1
        settings = dict(group, assembly="Content.IntegrationTests.dll", timeout=remaining)
        # Preserve each group's own evidence, even if an earlier group failed.
        status = execute_group(settings, group["priority"], output)
        failed = failed or status
    return failed


SHARD_CATALOG = Path(__file__).with_name("ci-shards.json")


def collect(args):
    state = Path(args.state)
    plan = load_json(state / "plan.json", {})
    selected = plan.get("selected") if isinstance(plan, dict) else None
    if (not isinstance(selected, dict) or plan.get("schema") != SCHEMA
            or any(selected.get(key) is not True for key in ("build", "unit", "gameplay"))
            or not isinstance(plan.get("shards"), list)):
        print("::error::The test plan is missing or invalid; completeness cannot be verified.", flush=True)
        write_summary("The test plan is missing or invalid. Test counts are unavailable.\n")
        return 1
    records = {p.stem: load_json(p, {}) for p in (state / "observations").glob("*.json")}
    required = {group["name"] for group in json.loads(SHARD_CATALOG.read_text())}
    planned = [group["name"] for group in plan["shards"]]
    expected = set(planned)
    missing = required - expected
    shard_count = len(expected | required)
    issues = [f"Missing configured shard: {name}" for name in sorted(missing)]
    if len(expected) != len(planned):
        issues.append("Duplicate shard names in the test plan")
    expected.add("unit")
    totals = {"unit": 0, "gameplay": 0}
    verified_shards = 0
    for name in sorted(expected):
        record = records.get(name)
        counters = record.get("counters", {}) if isinstance(record, dict) else {}
        executed = counters.get("executed") if isinstance(counters, dict) else None
        empty = name == "tests_unlisted" and isinstance(record, dict) and record.get("empty") is True
        if not isinstance(record, dict) or not record:
            issues.append(f"{name}: missing evidence")
            continue
        if record.get("reused"):
            issues.append(f"{name}: results belong to an earlier run")
            continue
        if record.get("valid") is not True or not successful_observation(record, empty):
            reason = "incomplete or failed test results"
            if record.get("timed_out"):
                reason = "test execution timed out"
            elif isinstance(counters, dict) and type(counters.get("failed")) is int and counters["failed"] > 0:
                reason = f"failed tests: {counters['failed']:,}"
            issues.append(f"{name}: {reason}")
        elif name != "unit":
            verified_shards += 1
        if type(executed) is int and executed > 0:
            totals["unit" if name == "unit" else "gameplay"] += executed
    complete = not issues
    summary = ("| Unit tests run | Gameplay tests run | Gameplay shards verified |\n"
               "| ---: | ---: | ---: |\n"
               f"| {totals['unit']:,} | {totals['gameplay']:,} | {verified_shards} / {shard_count} |\n")
    if issues:
        summary += "\nCounts reflect the results received.\n\n**Coverage issues**\n\n"
        items = [f"<li>{html.escape(issue)}</li>" for issue in issues]
        summary += "<ul>\n" + "\n".join(items[:5]) + "\n</ul>\n"
        if len(items) > 5:
            summary += (f"\n<details><summary>{len(items) - 5} more coverage issues</summary>\n<ul>\n"
                        + "\n".join(items[5:]) + "\n</ul>\n</details>\n")
    write_summary(summary)
    for issue in issues:
        print(f"::error::{issue}", flush=True)
    data = {key: plan.get(key) for key in ("schema", "source_sha", "source_tree", "head_sha", "run_id")}
    data.update(records=records, complete=complete)
    # Persist failed observations too: they are the first work on the next revision.
    save_json(state / "history" / "history.json", data)
    return 1 if issues else 0


def main():
    def interrupted(_signal, _frame):
        raise KeyboardInterrupt

    signal.signal(signal.SIGTERM, interrupted)
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=("execute", "collect"))
    parser.add_argument("--state", default=".ci")
    parser.add_argument("--unit", action="store_true")
    parser.add_argument("--lane")
    args = parser.parse_args()
    return execute(args) if args.mode == "execute" else collect(args)


if __name__ == "__main__":
    sys.exit(main())
