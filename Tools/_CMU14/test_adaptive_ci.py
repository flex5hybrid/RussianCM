"""CMU14: history must improve ordering without weakening the required evidence."""

import json
import contextlib
import io
import os
from pathlib import Path
import re
import subprocess
import tempfile
from types import SimpleNamespace
from textwrap import dedent
import unittest
from unittest.mock import patch
from ci_selection import may_select, complement
from ci_slot_replay import DEDICATED_POOL_SLOTS, Run, Timing, replay  # CMU14

from adaptive_ci import (ACCOUNT_SLOTS, LANE_BUDGET, LANE_LIMIT, POOL_RUN_LIMIT,  # CMU14
                         baseline_changes, collect, dependency_priority, plan_run,
                         execute, execute_group, group_seconds, history_inputs, priority_fixtures, save_json,
                         split_heavy)


class AdaptiveCiTests(unittest.TestCase):
    def test_preset_votes_are_selected_once_in_their_own_shard(self):
        shards = json.loads(Path(__file__).with_name("ci-shards.json").read_text(encoding="utf-8"))
        fixture = "Content.IntegrationTests._CMU14.Round.CMUPresetVoteTest"
        matching = [shard["name"] for shard in shards if shard["filter"] and may_select(shard["filter"], fixture)]
        self.assertEqual(matching, ["cmu_preset_vote"])
        main = next(shard for shard in shards if shard["name"] == "cmu")
        self.assertTrue(may_select(main["filter"], "Content.IntegrationTests._CMU14.Round.OtherTest"))

    def test_every_change_runs_all_groups(self):
        for path in ("README.md", "Content.CMU/Shared/Yautja/WeaponSystem.cs", "new-file.cs"):
            with self.subTest(path=path), tempfile.TemporaryDirectory() as directory, \
                    patch.dict(os.environ, {"CMU_CI_STATE": directory}), \
                    patch("adaptive_ci.source_graph_inputs", return_value=({}, False)):
                groups = [dict(name="one", filter="FullyQualifiedName~Alpha."),
                          dict(name="tests_unlisted", filter="")]
                result = plan_run([path], groups)
                self.assertTrue(result["unit"] and result["gameplay"])
                self.assertEqual({s["name"] for s in result["matrix"]["lane"]}, {"one", "tests_unlisted"})
                plan = json.loads((Path(directory) / "plan.json").read_text())
                fallback = next(s for s in plan["shards"] if s["name"] == "tests_unlisted")
                self.assertTrue(may_select(fallback["filter"], "Beta.New"))
                self.assertFalse(may_select(fallback["filter"], "Alpha.Existing"))
                # CMU14: both the named and catch-all shards respect the scheduled suite.
                for shard in plan["shards"]:
                    for fixture in ("Content.IntegrationTests.Tests.EntityTest", "Alpha.Localization.DatasetTest",
                                    "Alpha.GameRules.AntagGhostRoleTest", "Content.IntegrationTests.Tests.PostMapInitTest"):
                        self.assertFalse(may_select(shard["filter"], fixture))

    def test_runtime_complement_preserves_method_splits_and_precedence(self):
        expression = "FullyQualifiedName~Alpha. | FullyQualifiedName~Beta. & Name!~Slow"
        self.assertEqual(complement(expression), "(FullyQualifiedName!~Alpha. & (FullyQualifiedName!~Beta. | Name~Slow))")

    def test_baseline_includes_intermediate_failed_revision_and_deletions(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            def git(*args):
                return subprocess.check_output(["git", "-c", "user.name=CI", "-c", "user.email=ci@example.invalid",
                                                *args], cwd=root, stderr=subprocess.DEVNULL).decode().strip()
            git("init")
            (root / "old.cs").write_text("green")
            git("add", "."); git("commit", "-m", "green")
            baseline = git("rev-parse", "HEAD")
            (root / "old.cs").unlink()
            (root / "new.cs").write_text("failed revision")
            git("add", "."); git("commit", "-m", "failed revision")
            (root / "README.md").write_text("latest commit only changes documentation")
            git("add", "."); git("commit", "-m", "latest")
            self.assertEqual(set(baseline_changes(baseline, root)), {"old.cs", "new.cs", "README.md"})

    def test_dependency_closure_follows_types_events_and_prototype_parents_through_cycles(self):
        files = {
            "Content.Shared/Event.cs": "class WoundEvent {}",
            "Content.Shared/Helper.cs": "using Helpers; class MedicalHelper { WoundEvent ev; MedicalSystem owner; void Run() { ev.IsUsable(); } }",
            "Content.Shared/Extensions.cs": "namespace Helpers; static class Rules { public static bool IsUsable<T>(this T value) => true; }",
            "Content.Shared/System.cs": "class MedicalSystem { MedicalHelper helper; }",
            "Content.IntegrationTests/MedicalTest.cs": "namespace Tests; class MedicalTest { MedicalSystem system; }",
            "Resources/Prototypes/base.yml": "- type: entity\n  id: ParentItem\n",
            "Resources/Prototypes/child.yml": "- type: entity\n  id: ChildItem\n  parent: ParentItem\n",
            "Content.Tests/PrototypeTest.cs": 'namespace Tests; class PrototypeTest { string id = "ChildItem"; }',
            "Content.Tests/UnrelatedTest.cs": "namespace Tests; class UnrelatedTest { void Run() { value.IsUsable(); } }",
        }
        self.assertEqual(dependency_priority(files, ["Content.Shared/Event.cs"]), ["Tests.MedicalTest"])
        self.assertEqual(dependency_priority(files, ["Content.Shared/Extensions.cs"]), ["Tests.MedicalTest"])
        self.assertEqual(dependency_priority(files, ["Resources/Prototypes/base.yml"]), ["Tests.PrototypeTest"])

    def test_system_change_reaches_tests_using_spawned_components_without_naming_the_system(self):
        path = "Content.CMU/Shared/Fob/CrateSystem.cs"
        files = {path: "class CrateSystem { SharedRules rules; SubscribeLocalEvent<CrateComponent, OpenEvent>(OnOpen); }",
                 "Content.Shared/Storage/SharedRules.cs": "class SharedRules {}",
                 "Content.CMU/Shared/Fob/CrateComponent.cs": "class CrateComponent {}",
                 "Resources/Prototypes/crate.yml": "- type: entity\n  id: MyCrate\n  components:\n  - type: Crate\n",
                 "Content.IntegrationTests/CrateTest.cs": 'namespace Tests; class CrateTest { Spawn("MyCrate"); }',
                 "Content.IntegrationTests/UnrelatedTest.cs": "namespace Tests; class UnrelatedTest {}"}
        self.assertEqual(dependency_priority(files, [path]), ["Tests.CrateTest"])
        self.assertEqual(dependency_priority(files, ["Content.Shared/Storage/SharedRules.cs"]), ["Tests.CrateTest"])

    def test_dependency_graph_does_not_confuse_comments_nested_ids_or_other_namespaces_with_types(self):
        path = "Content.CMU/Shared/Fob/CrateSystem.cs"
        files = {
            path: 'namespace Feature; class CrateSystem { SubscribeLocalEvent<CrateComponent, OpenEvent>(OnOpen); }',
            "Content.CMU/Shared/Fob/CrateComponent.cs": 'namespace Feature; class CrateComponent {}',
            "Resources/Prototypes/crates.yml": '- type: entity\n  id: Crate\n  components:\n  - type: Crate\n    items:\n    - id: Welder\n- type: entity\n  id: OtherCrate\n',
            "Content.Server.Database/Model.cs": 'namespace Database; class Server { string role = "Crate"; } // record the incident',
            "Content.IntegrationTests/CrateTest.cs": 'namespace Tests; class CrateTest { [Test] void Example() { Spawn("Crate"); } }',
            "Content.IntegrationTests/OtherTest.cs": 'namespace Tests; class OtherTest { [Test] void Example() { Server.Run(); Spawn("Welder"); Spawn("OtherCrate"); } }',
        }
        self.assertEqual(dependency_priority(files, [path]), ["Tests.CrateTest"])

    def test_partial_history_prioritizes_failures_without_replacing_split_timings(self):
        histories = {
            "baseline": {"source_sha": "a" * 40, "complete": True, "records": {
                "heavy": {"seconds": 400}, "heavy_2": {"seconds": 400}}},
            "latest": {"complete": False, "records": {"heavy_2": {
                "seconds": 10, "status": 1,
                "cases": [dict(fixture="Feature.Failed", outcome="Failed", seconds=10)],
            }}},
        }
        with tempfile.TemporaryDirectory() as directory, \
                patch.dict(os.environ, {"CMU_CI_STATE": directory}), \
                patch("adaptive_ci.history_inputs", return_value=histories), \
                patch("adaptive_ci.baseline_changes", return_value=[]), \
                patch("adaptive_ci.git", return_value="a" * 40):
            plan_run(None,
                     [dict(name="heavy", filter="FullyQualifiedName~Feature.")])
            plan = json.loads((Path(directory) / "plan.json").read_text())
            shard, = plan["shards"]
            self.assertEqual(shard["seconds"], 800)
            self.assertEqual(shard["priority"], ["Feature.Failed"])
            self.assertEqual(shard["rank"], 0)

    def test_split_covers_each_fixture_once(self):
        cases = [dict(fixture=f"Feature.{name}", seconds=seconds)
                 for name, seconds in zip("ABCD", (900, 650, 650, 750))]
        heavy = dict(name="heavy", filter="FullyQualifiedName~Feature.", rank=2,
                     seconds=2950, priority=[])
        pieces = split_heavy([heavy], {"heavy": dict(seconds=2950, cases=cases)})
        for case in cases:
            self.assertEqual(sum(may_select(piece["filter"], case["fixture"]) for piece in pieces), 1)

    def test_long_groups_split_by_recorded_time_and_keep_unrecorded_tests(self):
        cases = [dict(fixture=f"Feature.{name}", seconds=seconds) for name, seconds in zip("ABCD", (900, 300, 300, 900))]
        heavy = dict(name="heavy", filter="FullyQualifiedName~Feature.", workers=1, hang="20m", rank=1, seconds=1800,
                     priority=["Feature.A", "Feature.Unseen"])
        small = dict(name="small", filter="FullyQualifiedName~Feature.", workers=2, hang="5m", rank=2, seconds=300, priority=[])
        pieces = split_heavy([heavy, small], {"heavy": dict(seconds=2400, cases=cases)})
        self.assertEqual([p["name"] for p in pieces], ["heavy_2", "heavy", "small"])
        self.assertIs(pieces[2], small)
        self.assertEqual([[may_select(p["filter"], f"Feature.{name}.") for name in "ABCD"] for p in pieces[:2]],
                         [[True, True, False, False], [False, False, True, True]])
        self.assertEqual([p["name"] for p in pieces[:2] if may_select(p["filter"], "Feature.New.")], ["heavy"])
        self.assertEqual([p["priority"] for p in pieces[:2]], [["Feature.A"], ["Feature.Unseen"]])
        # The final range stays with the parent, so both pieces carry a 1200 s estimate here.
        self.assertEqual([p["seconds"] for p in pieces[:2]], [1200, 1200])
        self.assertEqual((pieces[0]["workers"], pieces[0]["hang"], pieces[0]["rank"]), (1, "20m", 1))
        history = {p["name"]: dict(seconds=p["seconds"], cases=[c for c in cases if may_select(p["filter"], c["fixture"] + ".")])
                   for p in pieces[:2]}
        self.assertEqual(group_seconds(dict(history, heavier=dict(seconds=99), heavy_1x=dict(seconds=1)), "heavy"), 2400)
        self.assertEqual([(p["name"], p["filter"]) for p in split_heavy([dict(heavy, seconds=600)], history)],
                         [(p["name"], p["filter"]) for p in pieces[:2]])
        self.assertEqual(split_heavy([heavy], {"heavy": dict(seconds=2400, cases=[])}), [heavy])
        with self.assertRaises(ValueError):
            plan_run(None,
                     [dict(name="heavy_1", filter="FullyQualifiedName~Feature.")])

    def test_split_pieces_keep_their_recorded_wall_time_as_fixtures_move(self):
        cases = [dict(fixture=f"Feature.{name}", seconds=seconds) for name, seconds in zip("ABCD", (900, 300, 300, 900))]
        heavy = dict(name="heavy", filter="FullyQualifiedName~Feature.", rank=2, seconds=2000, priority=[])
        # Per-test durations leave out the pool work between tests: the part ran 880 s where its
        # durations suggest 1000, the parent 1120 s where they suggest 1000.
        stable = {"heavy": dict(seconds=1120, cases=cases[2:]), "heavy_2": dict(seconds=880, cases=cases[:2])}
        pieces = split_heavy([heavy], stable)
        self.assertEqual([p["name"] for p in pieces], ["heavy_2", "heavy"])
        self.assertEqual([p["seconds"] for p in pieces], [880, 1120])
        # The part is a name prefix and grows as timings drift. B moving into it must not cost the
        # parent a record that still describes most of what the parent runs.
        pieces = split_heavy([heavy], {"heavy": dict(seconds=1120, cases=cases[1:]), "heavy_2": dict(seconds=880, cases=cases[:1])})
        self.assertEqual([p["seconds"] for p in pieces], [880, 1120])
        # A record counts while the piece still runs at least half the fixtures that run timed.
        wide = [dict(fixture=f"Feature.{name}", seconds=seconds) for name, seconds in zip("ABCDEF", (100, 100, 100, 100, 800, 800))]
        history = {"heavy": dict(seconds=2000, cases=wide), "heavy_2": dict(seconds=500, cases=wide[:1]),
                   "heavy_3": dict(seconds=600, cases=wide[4:5])}
        pieces = split_heavy([heavy], history)
        # The 500 s piece sits under the ten-minute floor and folds into its sibling.
        self.assertEqual([round(p["seconds"], 1) for p in pieces], [1100, 855.2])
        # A piece the latest run cut has no measured time, so it takes the whole lane budget.
        pieces = split_heavy([heavy], stable, None, {"heavy": dict(seconds=740, status=124, cases=cases[2:3])})
        self.assertEqual([p["seconds"] for p in pieces], [880, 1200])
        # A later cut raises the estimate to at least the observed time.
        pieces = split_heavy([heavy], stable, None, {"heavy": dict(seconds=1500, status=124, cases=cases[2:3])})
        parent = next(piece for piece in pieces if piece["name"] == "heavy")
        self.assertGreaterEqual(parent["seconds"], 1500)
        # Parts without complete records must not hide a cut parent behind its range estimate.
        pieces = split_heavy([heavy], {"heavy": dict(seconds=2000, cases=cases)}, None,
                             {"heavy": dict(seconds=1500, status=124, cases=cases[2:3])})
        parent = next(piece for piece in pieces if piece["name"] == "heavy")
        self.assertGreaterEqual(parent["seconds"], 1500)

    def test_recent_group_timeout_raises_placement_estimate(self):
        passed = {"gameplay": {"seconds": 700}, "gameplay_2": {"seconds": 400}}
        latest = {"gameplay": {"seconds": 1450, "status": 124},
                  "gameplay_2": {"seconds": 0, "status": 124}}
        self.assertEqual(group_seconds(passed, "gameplay", latest), 1850)

    def test_finished_group_in_a_red_run_raises_the_green_estimate(self):
        # Only a green run writes complete history, so while the branch is red the finished groups of
        # red runs are the only fresh measurements of a growing suite. A red run never lowers an estimate.
        passed = {"gameplay": {"seconds": 628, "status": 0}}
        self.assertEqual(group_seconds(passed, "gameplay", {"gameplay": dict(seconds=695, status=0, valid=True)}), 695)
        self.assertEqual(group_seconds(passed, "gameplay", {"gameplay": dict(seconds=500, status=0, valid=True)}), 628)
        self.assertEqual(group_seconds(passed, "gameplay", {"gameplay": dict(seconds=900, status=0, valid=False)}), 628)
        self.assertEqual(group_seconds(passed, "gameplay", {"gameplay": dict(seconds=900, status=1)}), 628)
        self.assertEqual(group_seconds(passed, "gameplay", {"gameplay": dict(seconds=900, status=143)}), 628)
        self.assertEqual(group_seconds(passed, "gameplay", {"gameplay": dict(seconds=900)}), 628)
        cases = [dict(fixture=f"Feature.{name}", seconds=seconds) for name, seconds in zip("ABCD", (900, 300, 300, 900))]
        heavy = dict(name="heavy", filter="FullyQualifiedName~Feature.", rank=2, seconds=2000, priority=[])
        stable = {"heavy": dict(seconds=1120, cases=cases[2:]), "heavy_2": dict(seconds=880, cases=cases[:2])}
        pieces = split_heavy([heavy], stable, None, {"heavy": dict(seconds=1300, status=0, valid=True, cases=cases[2:])})
        self.assertEqual([p["seconds"] for p in pieces], [880, 1300])
        for seconds, observed_cases in ((1000, cases[2:]), (1300, cases[:2])):
            pieces = split_heavy([heavy], stable, None, {
                "heavy": dict(seconds=seconds, status=0, valid=True, cases=observed_cases)})
            self.assertEqual([p["seconds"] for p in pieces], [880, 1120])
        histories = {
            "baseline": {"source_sha": "a" * 40, "complete": True, "records": {
                "heavy": {"seconds": 628, "status": 0}, "small": {"seconds": 100, "status": 0}}},
            "latest": {"complete": False, "records": {
                "heavy": {"seconds": 695, "status": 0, "valid": True},
                "small": {"seconds": 60, "status": 0, "valid": True},
                "failed": {"seconds": 50, "status": 1, "cases": []}}},
        }
        with tempfile.TemporaryDirectory() as directory, \
                patch.dict(os.environ, {"CMU_CI_STATE": directory}), \
                patch("adaptive_ci.history_inputs", return_value=histories), \
                patch("adaptive_ci.baseline_changes", return_value=[]), \
                patch("adaptive_ci.git", return_value="a" * 40):
            plan_run(None,
                     [dict(name="heavy", filter="FullyQualifiedName~Feature."),
                      dict(name="small", filter="FullyQualifiedName~Other."),
                      dict(name="failed", filter="FullyQualifiedName~Third.")])
            plan = json.loads((Path(directory) / "plan.json").read_text())
            self.assertEqual({s["name"]: s["seconds"] for s in plan["shards"]},
                             {"heavy": 695, "small": 100, "failed": 1200})

    def test_a_group_a_lane_can_absorb_is_not_split(self):
        # Staging #776 recorded `cmu` at 1260 s over its two pieces. Split again at that size and the
        # part takes all but four fixtures, so its record no longer describes it and it gets cut.
        cases = [dict(fixture=f"Feature.{name}", seconds=seconds) for name, seconds in zip("AB", (700, 500))]
        heavy = dict(name="heavy", filter="FullyQualifiedName~Feature.", rank=2, seconds=1300, priority=[])
        pieces = split_heavy([heavy], {"heavy": dict(seconds=1300, cases=cases)})
        self.assertEqual([(p["name"], p["seconds"]) for p in pieces], [("heavy", 1300)])
        pieces = split_heavy([heavy], {"heavy": dict(seconds=1600, cases=cases)})
        self.assertEqual([p["name"] for p in pieces], ["heavy_2", "heavy"])

    def test_measured_short_split_rejoins_its_parent_when_it_fits(self):
        shard = dict(name="heavy", filter="FullyQualifiedName~Feature.",
                     min_parts=2, seconds=870, priority=["Feature.A"])
        history = {
            "heavy_2": dict(seconds=690, cases=[dict(fixture="Feature.A", seconds=600)]),
            "heavy": dict(seconds=180, cases=[dict(fixture="Feature.B", seconds=100)]),
        }
        piece, = split_heavy([shard], history, {"Feature.A", "Feature.B"})
        self.assertEqual((piece["name"], piece["filter"], piece["seconds"], piece["priority"]),
                         ("heavy", shard["filter"], 870, ["Feature.A"]))

    def test_historical_split_drops_removed_fixtures_and_uses_partial_timings(self):
        shard = dict(name="heavy", filter="FullyQualifiedName~Feature.", seconds=2800, priority=[], cold=True)
        history = {"heavy_2": dict(seconds=1400, cases=[dict(fixture="Feature.Deleted", seconds=1400)]),
                   "heavy": dict(seconds=1400, cases=[dict(fixture="Feature.Old", seconds=1400)])}
        partial = {"heavy": dict(seconds=1400, cases=[dict(fixture="Feature.New", seconds=1400)])}
        current = {"Feature.Old", "Feature.New", "Feature.Unseen"}
        pieces = split_heavy([shard], history, current, partial)
        self.assertEqual([part["name"] for part in pieces], ["heavy_2", "heavy"])
        self.assertFalse(any("Feature.Deleted" in part["filter"] for part in pieces))
        self.assertTrue(may_select(pieces[0]["filter"], "Feature.New"))
        self.assertTrue(may_select(pieces[-1]["filter"], "Feature.Unseen"))
        self.assertFalse(pieces[0]["cold"])
        self.assertTrue(pieces[-1]["cold"])

    def test_matrix_lists_every_shard_independent_of_runner_capacity(self):
        shards = [dict(name=f"shard{index}", filter="FullyQualifiedName~Feature.")
                  for index in range(POOL_RUN_LIMIT + 1)]  # CMU14
        with tempfile.TemporaryDirectory() as directory, \
                patch.dict(os.environ, {"CMU_CI_STATE": directory, "CI_GAMEPLAY_RUNNER": ""}), \
                patch("adaptive_ci.history_inputs", return_value={}), \
                patch("adaptive_ci.git", return_value="a" * 40):
            result = plan_run(None, shards)
            plan = json.loads((Path(directory) / "plan.json").read_text())
        lanes = result["matrix"]["lane"]
        self.assertEqual(len({lane["name"] for lane in lanes}), POOL_RUN_LIMIT + 1)  # CMU14
        self.assertEqual(plan["gameplay_admission"], "standard")
        self.assertEqual([lane["name"] for lane in lanes], [shard["name"] for shard in plan["shards"]])
        self.assertTrue(all("slot" not in lane for lane in lanes))
        self.assertEqual([lane["index"] for lane in lanes], list(range(1, len(lanes) + 1)))
        self.assertEqual({lane["total"] for lane in lanes}, {len(lanes)})

    # CMU14 method
    def test_replay_shares_standard_slots_and_limits_each_run(self):
        def run(name, count, duration, created=0):
            shards = [{"name": str(slot)} for slot in range(count)]
            records = {shard["name"]: {"seconds": duration} for shard in shards}
            return Run(name, shards, records, Timing(created=created))

        first = run("first", POOL_RUN_LIMIT + 1, 100)
        second = run("second", POOL_RUN_LIMIT, 10, created=10)
        self.assertEqual(replay([first, second], "standard"), [(None, 200), (None, 10)])

    def test_replay_pool_queues_a_second_run_when_the_pool_is_full(self):  # CMU14
        count = DEDICATED_POOL_SLOTS // 2
        shards = [{"name": str(slot)} for slot in range(count)]
        records = {shard["name"]: {"seconds": 100} for shard in shards}
        first = Run("first", shards, records, Timing(), admission="pool")
        peer = Run("peer", shards, records, Timing(), admission="pool")
        second = Run("second", [{"name": "a"}, {"name": "b"}],
                     {"a": {"seconds": 10}, "b": {"seconds": 10}}, Timing(created=10), admission="pool")
        self.assertEqual(replay([first, peer, second], "recorded"), [(None, 100), (None, 100), (None, 100)])

    def test_workflow_runs_every_planned_lane_and_outlasts_its_budget(self):
        lanes = Path(".github/workflows/ci.yml").read_text(encoding="utf-8").split("  integration-tests:", 1)[1]
        lanes = lanes.split("  required-checks:", 1)[0]
        self.assertRegex(lanes, rf"(?m)^      max-parallel: {POOL_RUN_LIMIT}$")
        self.assertGreaterEqual(ACCOUNT_SLOTS - POOL_RUN_LIMIT, POOL_RUN_LIMIT)  # CMU14: room for a second run.
        self.assertIn("vars.CMU_GAMEPLAY_RUNNER == 'cmu-gameplay-14' && 'cmu-gameplay-14' || 'ubuntu-latest'", lanes)
        self.assertNotRegex(lanes, r"(?m)^\s*concurrency:")
        self.assertIn("name: Tests (${{ matrix.lane.index }}/${{ matrix.lane.total }}) ${{ matrix.lane.name }}", lanes)
        self.assertLess(lanes.index("background: true"), lanes.index("Checkpoint gameplay at 2 minutes"))
        self.assertLess(lanes.index("Checkpoint gameplay at 28 minutes"), lanes.index("- wait: gameplay"))
        self.assertGreater(int(re.search(r"timeout-minutes:\s*(\d+)", lanes)[1]) * 60, LANE_BUDGET)
        self.assertGreater(int(re.search(r"timeout-minutes:\s*(\d+)", lanes)[1]) * 60, LANE_LIMIT)
        job_limit = int(re.search(r"timeout-minutes:\s*(\d+)", lanes)[1])
        cutoff = int(re.search(r"\+ (\d+) \* 60", lanes)[1])
        archive_timeout = int(re.search(r"- name: Lane .*\n.*\n\s+timeout-minutes: (\d+)", lanes)[1])
        self.assertLess(archive_timeout, cutoff - LANE_LIMIT // 60)
        self.assertGreater(job_limit, cutoff)

    def test_stale_estimates_do_not_cut_a_group_to_reserve_time_for_another(self):
        shards = [dict(name=name, filter=f"FullyQualifiedName~Feature.{name}.")
                  for name in ("first", "second")]
        with tempfile.TemporaryDirectory() as directory, \
                patch.dict(os.environ, {"CMU_CI_STATE": directory, "CI_LANE_DEADLINE": "1980"}), \
                patch("adaptive_ci.history_inputs", return_value={"latest": {"complete": True, "records": {
                    "first": {"status": 0, "seconds": 800}, "second": {"status": 0, "seconds": 700}}}}), \
                patch("adaptive_ci.git", return_value="a" * 40), \
                patch("adaptive_ci.time.time", return_value=60), \
                patch("adaptive_ci.subprocess.check_output", return_value=""), \
                patch("adaptive_ci.os.chdir"), \
                patch("adaptive_ci.execute_group") as run:
            def complete(settings, _priority, _output):
                elapsed = {"first": 1160, "second": 600}[settings["name"]]
                return 0 if elapsed < settings["timeout"] else 124

            run.side_effect = complete
            result = plan_run(None, shards)
            plan = json.loads((Path(directory) / "plan.json").read_text())
            self.assertEqual([shard["seconds"] for shard in plan["shards"]], [800, 700])
            for lane in result["matrix"]["lane"]:
                self.assertEqual(execute(SimpleNamespace(state=directory, unit=False, lane=lane["name"])), 0)
            self.assertEqual([call.args[0]["name"] for call in run.call_args_list], ["first", "second"])
            run.reset_mock()
            with patch.dict(os.environ, {"CI_LANE_DEADLINE": str(60 + LANE_LIMIT - 1)}), \
                    contextlib.redirect_stdout(io.StringIO()) as output:
                self.assertEqual(execute(SimpleNamespace(state=directory, unit=False, lane="first")), 1)
            run.assert_not_called()
            self.assertIn("Gameplay setup overran before tests started.", output.getvalue())

    def test_failure_labels_follow_current_verdict_and_clear_only_at_night(self):
        workflow = Path(".github/workflows/ci-retry-infra.yml").read_text(encoding="utf-8")
        step = workflow.split('      - name: "Update S: CI Failure label"', 1)[1]
        script = dedent(step.split("          script: |\n", 1)[1].split("      - name: Retry after", 1)[0])
        harness = """
const assert = require('node:assert/strict');
const reconcile = new (Object.getPrototypeOf(async function() {}).constructor)('github', 'context', 'core', process.argv[1]);
const source = {id: 7, owner: {login: 'fork'}};
const pr = {number: 1, state: 'open', base: {ref: 'master'}, head: {ref: 'topic', sha: 'abc', repo: source},
            labels: [{name: 'S: CI Failure'}]};
const run = {id: 8, run_attempt: 2, head_repository: source, head_sha: 'abc', head_branch: 'topic',
             status: 'completed', pull_requests: []};
async function check(nightly, verdict, expected, {latest = run, open = [pr], current = pr} = {}) {
  const writes = [];
  const github = {paginate: (fn, args) => fn(args), rest: {
    actions: {listWorkflowRuns: () => ({data: {workflow_runs: [latest]}}),
      listJobsForWorkflowRunAttempt: ({attempt_number}) => {
        assert.equal(attempt_number, latest.run_attempt);
        return [{name: 'Required Checks', conclusion: verdict}];
      }},
    pulls: {list: () => open, get: () => ({data: current})},
    issues: {addLabels: p => writes.push(['add', p.issue_number]),
             removeLabel: async p => writes.push(['remove', p.issue_number])}
  }};
  await reconcile(github, {repo: {}, eventName: nightly ? 'schedule' : 'workflow_run',
                           payload: nightly ? {} : {workflow_run: run}}, {setFailed: assert.fail});
  assert.deepEqual(writes, expected);
}
(async () => {
  await check(false, 'failure', [['add', 1]]);
  await check(false, 'success', []);
  await check(true, 'success', [['remove', 1]]);
  await check(true, 'failure', []);
  await check(true, 'skipped', []);
  await check(true, 'success', [], {latest: {...run, status: 'in_progress'}});
  await check(true, 'success', [], {current: {...pr, head: {...pr.head, sha: 'new'}}});
  await check(true, 'success', [], {open: [{...pr, labels: []}]});
  const open = [pr, {...pr, number: 2, base: {ref: 'staging'}}];
  await check(true, 'success', [], {open});
  await check(true, 'success', [['remove', 1]], {open, latest: {...run, pull_requests: [{number: 1}]}});
})().catch(error => {console.error(error); process.exitCode = 1;});
"""
        subprocess.run(["node", "-e", harness, script], check=True, timeout=10)

    def test_retry_keeps_older_master_pushes_without_retrying_test_failures(self):
        workflow = Path(".github/workflows/ci-retry-infra.yml").read_text(encoding="utf-8")
        # script = dedent(workflow.split("          script: |\n", 1)[1])  # CMU14: stop before the watchdog job.
        retry_step = workflow.split("      - name: Retry after CI has finished\n", 1)[1]
        script = dedent(retry_step.split("          script: |\n", 1)[1].split("\n  # CMU14: the runner", 1)[0])
        harness = """
const assert = require('node:assert/strict');
const AsyncFunction = Object.getPrototypeOf(async function () {}).constructor;
const retry = new AsyncFunction('github', 'context', 'core', process.argv[1]);
async function scenario(event, branch, attempt, lines, expected, failedStep = 'Run gameplay groups',
                        jobConclusion = 'failure', annotations = []) {
  const head = { id: 9, owner: { login: 'author' } };
  const run = { id: 1, event, head_branch: branch, head_sha: 'old', head_repository: head,
                status: 'completed', conclusion: 'failure', run_attempt: attempt };
  let retried = 0;
  const github = { paginate: (method, args) => method(args), rest: {
    checks: { listAnnotations: ({ check_run_id }) => {
      assert.equal(check_run_id, 4);
      return annotations;
    } },
    pulls: { list: () => [{ state: 'open', draft: false, head: { repo: head, sha: 'old' },
                            base: { ref: 'master' }, number: 2 }] },
    actions: {
      getWorkflowRun: () => ({ data: run }),
      listWorkflowRuns: () => ({ data: { workflow_runs: [{ id: 2, head_repository: head }] } }),
      listJobsForWorkflowRunAttempt: () => [{ id: 3, name: 'Tests (first)', conclusion: jobConclusion,
        check_run_url: 'https://api.github.com/repos/org/repo/check-runs/4',
        steps: [{ name: 'Run gameplay groups', conclusion: null },
                ...(failedStep ? [{ name: failedStep, conclusion: 'failure' }] : [])] }],
      downloadJobLogsForWorkflowRun: async () => {
        if (lines === null) throw Object.assign(new Error('Logs unavailable'), { status: 404 });
        return { data: lines.map(line => '2026-11-29T00:00:00Z ' + line).join('\\n') };
      },
      reRunWorkflowFailedJobs: ({ run_id }) => { assert.equal(run_id, run.id); retried++; }
    }
  }};
  await retry(github, { repo: {}, payload: { workflow_run: run } }, { info() {} });
  assert.equal(retried, expected);
}
(async () => {
  const shutdown = '##[error]The runner has received a shutdown signal.';
  const setup = '##[error]Gameplay setup overran before tests started.';
  await scenario('push', 'master', 1, [shutdown], 1);
  await scenario('push', 'master', 1, [setup], 1);
  await scenario('push', 'master', 1,
    ["##[error]The action 'Lane first' has timed out after 6 minutes."], 1, 'Lane first');
  await scenario('push', 'master', 1,
    ["##[error]The action 'Run gameplay groups' has timed out after 30 minutes."], 0);
  await scenario('push', 'master', 1, [shutdown, '  Failed Example [1 s]'], 0);
  await scenario('push', 'master', 1, [shutdown, 'first / full: wall-clock timeout after 1800s'], 0);
  const timeout = [{ annotation_level: 'failure', message: 'The job has exceeded the maximum execution time of 42m0s' }];
  await scenario('push', 'master', 1, null, 1, null, 'cancelled', timeout);
  await scenario('push', 'master', 1, null, 0, null, 'cancelled');
  await scenario('push', 'master', 1, [], 1, null, 'timed_out');
  await scenario('push', 'master', 1, ['  Failed Example [1 s]'], 0, null, 'cancelled', timeout);
  await scenario('push', 'master', 1, ['first / full: wall-clock timeout after 1800s'], 0, null, 'timed_out');
  await scenario('push', 'master', 1, [], 0, 'Run gameplay groups', 'timed_out');
  await scenario('push', 'master', 2, null, 0, null, 'cancelled', timeout);
  await scenario('push', 'master', 2, [setup], 0);
  await scenario('push', 'staging', 1, [shutdown], 0);
  await scenario('pull_request', 'feature', 1, [shutdown], 0);
})().catch(error => { console.error(error); process.exitCode = 1; });
"""
        subprocess.run(["node", "-e", harness, script], check=True, timeout=10)

    # CMU14: exercise cancellation and retry using GitHub metadata, not a real workflow.
    def test_watchdog_restarts_only_overdue_runs_without_other_failures(self):
        workflow = Path(".github/workflows/ci-retry-infra.yml").read_text(encoding="utf-8")
        script = dedent(workflow.split("    - name: Cancel and retry overdue gameplay runs\n", 1)[1]
                        .split("        script: |\n", 1)[1])
        harness = """
const assert = require('node:assert/strict');
const AsyncFunction = Object.getPrototypeOf(async function () {}).constructor;
const watchdog = new AsyncFunction('github', 'context', 'core', 'setTimeout', process.argv[1]);
async function scenario(minutes, attempt, failed, cancelled, expectedCancel, expectedRetry, log = null) {
  const run = { id: 1, run_attempt: attempt, event: 'push', head_branch: 'master', workflow_id: 1 };
  const jobs = [{ id: 2, name: 'Tests (1/1) example', status: 'in_progress',
    started_at: new Date(Date.now() - minutes * 60000).toISOString(),
    steps: [{ name: 'Run gameplay groups', status: 'in_progress',
      started_at: new Date(Date.now() - minutes * 60000).toISOString() }] }];
  if (failed) jobs.push({ name: 'Unit Tests', status: 'completed', conclusion: 'failure' });
  let cancels = 0, retries = 0;
  const actions = {
    listWorkflowRuns: () => [run],
    listJobsForWorkflowRunAttempt: () => jobs,
    cancelWorkflowRun: () => {
      cancels++;
      if (cancelled) Object.assign(jobs[0], { status: 'completed', conclusion: 'cancelled' });
    },
    downloadJobLogsForWorkflowRun: async ({ job_id }) => {
      assert.equal(job_id, jobs[0].id);
      if (log === null) throw Object.assign(new Error('Logs unavailable'), { status: 404 });
      return { data: log };
    },
    getWorkflowRun: () => ({ data: { ...run, status: cancelled ? 'completed' : 'in_progress',
      conclusion: cancelled ? 'cancelled' : null } }),
    reRunWorkflow: () => { retries++; },
  };
  const github = { paginate: (method, args) => method(args), rest: { actions } };
  await watchdog(github, { repo: {} }, { info() {}, warning() {} }, resolve => resolve());
  assert.equal(cancels, expectedCancel);
  assert.equal(retries, expectedRetry);
}
(async () => {
  await scenario(34, 1, false, true, 0, 0);
  await scenario(36, 1, false, true, 1, 1);
  await scenario(36, 2, false, true, 1, 0);
  await scenario(36, 1, true, true, 1, 0);
  await scenario(36, 1, false, false, 1, 0);
  await scenario(36, 1, false, true, 1, 0, '2026-11-30T15:30:00Z   |   Failed Example [1 s]');
  await scenario(36, 1, false, true, 1, 0, '2026-11-30T15:36:00Z Test host hang: 5 minutes');
})().catch(error => { console.error(error); process.exitCode = 1; });
"""
        subprocess.run(["node", "-e", harness, script], check=True, timeout=10)

    def test_group_phases_share_the_configured_timeout(self):
        status, calls, _ = self.run_sequence([self.result(), self.result()], budget=100)
        self.assertEqual(status, 0)
        self.assertEqual([call.timeout for call in calls], [100, 90])

    def test_exhausted_budget_skips_process_launch_and_records_failure(self):
        for budget, responses in ((0, []), (10, [self.result()])):
            with self.subTest(budget=budget):
                status, calls, observation = self.run_sequence(responses, budget=budget)
                self.assertEqual(len(calls), len(responses))
                self.assertEqual(status, 124)
                self.assertFalse(observation["valid"])

    def test_early_pass_requires_failures_or_measured_small_affected_fixtures(self):
        self.assertEqual(priority_fixtures({}, ["Tests.UnknownCost"]), [])
        record = dict(seconds=100, cases=[dict(fixture="Tests.Failed", outcome="Failed", seconds=60),
                      dict(fixture="Tests.Small", outcome="Passed", seconds=10),
                      dict(fixture="Tests.Expensive", outcome="Passed", seconds=70)])
        self.assertEqual(priority_fixtures(record, ["Tests.Small", "Tests.Expensive"]), ["Tests.Failed", "Tests.Small"])

    def test_pr_history_cannot_authorize_reuse_and_mismatched_metadata_is_rejected(self):
        with tempfile.TemporaryDirectory() as directory:
            state = Path(directory)
            meta = dict(id=42, head_sha="a" * 40, event="pull_request", conclusion="success",
                        head_branch="master", head_repository="org/repo")
            data = dict(schema=1, run_id="42", head_sha="a" * 40, source_sha="a" * 40, records={}, complete=True)
            save_json(state / "imports/trusted/history.json", data)
            provenance = dict(repository="org/repo", default_branch="master", trusted=meta)
            save_json(state / "provenance.json", provenance)
            self.assertNotIn("trusted", history_inputs(state))
            meta["event"] = "push"
            save_json(state / "provenance.json", provenance)
            self.assertIn("trusted", history_inputs(state))
            data["source_sha"] = "b" * 40
            save_json(state / "imports/trusted/history.json", data)
            self.assertNotIn("trusted", history_inputs(state))
            (state / "imports/trusted/history.json").write_text("broken download")
            self.assertEqual(history_inputs(state), {})

    def run_sequence(self, responses, priority=None, budget=None):
        calls = []
        with tempfile.TemporaryDirectory() as directory:
            def runner(args):
                calls.append(args)
                response = responses[len(calls) - 1]
                save_json(Path(args.log).with_suffix(".json"), response)
                return response["status"]
            settings = dict(name="unit", assembly="unit.dll", filter="FullyQualifiedName~Tests.",
                            timeout=720 if budget is None else budget)
            with patch.dict(os.environ, {"GITHUB_STEP_SUMMARY": str(Path(directory) / "summary.md")}), \
                    contextlib.redirect_stdout(io.StringIO()):
                status = execute_group(settings, priority or ["Tests.PreviousFailure"], directory, runner)
            observed = json.loads((Path(directory) / "unit.json").read_text())
            return status, calls, observed

    def result(self, status=0, executed=1):
        return dict(status=status, valid=status == 0 and executed > 0, empty=status == 0 and executed == 0, counters=dict(executed=executed, passed=executed),
                    seconds=10, cases=[])

    def test_successful_priority_is_excluded_from_remainder_and_shares_one_time_budget(self):
        status, calls, observed = self.run_sequence([self.result(), self.result()])
        self.assertEqual(status, 0)
        self.assertEqual(len(calls), 2)
        self.assertIn("FullyQualifiedName~Tests.PreviousFailure.", calls[0].command[calls[0].command.index("--filter") + 1])
        self.assertIn("FullyQualifiedName!~Tests.PreviousFailure.", calls[1].command[calls[1].command.index("--filter") + 1])
        self.assertEqual(calls[1].timeout, 710)
        self.assertEqual(observed["counters"]["executed"], 2)

    def test_failed_priority_stays_failed_without_retrying_until_green(self):
        status, calls, observed = self.run_sequence([self.result(status=1)])
        self.assertEqual(status, 1)
        self.assertEqual(len(calls), 1)
        self.assertFalse(observed["valid"])

    def test_completed_priority_failure_keeps_verdict_and_runs_the_remainder(self):
        failed = self.result(status=1)
        failed["counters"].update(outcome="failed", failed=1, passed=0)
        status, calls, observed = self.run_sequence([failed, self.result()])
        self.assertEqual(len(calls), 2)
        self.assertEqual(status, 1)
        self.assertEqual(observed["counters"]["executed"], 2)

        timeout = dict(self.result(status=124), seconds=1790)
        status, _, observed = self.run_sequence([failed, timeout], budget=1800)
        self.assertEqual(status, 1)
        self.assertEqual(observed["counters"]["failed"], 1)
        self.assertEqual(group_seconds({}, "unit", {"unit": observed}), 1800)

    def test_ignored_priority_filter_cannot_create_duplicate_success_evidence(self):
        first = dict(self.result(), cases=[dict(id="same-test", outcome="Passed")])
        status, calls, observed = self.run_sequence([first, first])
        self.assertNotEqual(status, 0)
        self.assertFalse(observed["valid"])

    def test_priority_success_cannot_mask_missing_remainder_evidence(self):
        status, _, observed = self.run_sequence([self.result(), {"status": 0}])
        self.assertNotEqual(status, 0)
        self.assertFalse(observed["valid"])

    def test_stale_priority_falls_back_to_full_selection_and_both_empty_is_failure(self):
        status, calls, observed = self.run_sequence([self.result(executed=0), self.result()])
        self.assertEqual(status, 0)
        self.assertEqual(calls[1].command[calls[1].command.index("--filter") + 1], "FullyQualifiedName~Tests.")
        self.assertFalse(calls[1].allow_empty)
        status, _, observed = self.run_sequence([self.result(executed=0), self.result(executed=0)])
        self.assertNotEqual(status, 0)
        self.assertFalse(observed["valid"])

    def test_aggregate_rejects_missing_groups_and_saves_failures_for_next_run(self):
        with tempfile.TemporaryDirectory() as directory, contextlib.redirect_stdout(io.StringIO()):
            state = Path(directory)
            self.assertEqual(collect(SimpleNamespace(state=directory)), 1)
            save_json(state / "plan.json", dict(schema=1, selected=dict(build=True, unit=True, gameplay=True),
                                                shards=[dict(name="gameplay")]))
            catalog = state / "shards.json"
            save_json(catalog, [dict(name="gameplay")])
            with patch("adaptive_ci.SHARD_CATALOG", catalog), \
                    patch.dict(os.environ, {"GITHUB_STEP_SUMMARY": str(state / "summary.md")}):
                save_json(state / "observations/unit.json", self.result())
                self.assertEqual(collect(SimpleNamespace(state=directory)), 1)
                summary = (state / "summary.md").read_text(encoding="utf-8")
                self.assertIn("gameplay: missing evidence", summary)
                self.assertIn("| 1 | 0 | 0 / 1 |", summary)
                save_json(state / "observations/gameplay.json", dict(self.result(executed=25), reused=True))
                (state / "summary.md").unlink()
                self.assertEqual(collect(SimpleNamespace(state=directory)), 1)
                summary = (state / "summary.md").read_text(encoding="utf-8")
                self.assertIn("earlier run", summary)
                self.assertIn("| 1 | 0 | 0 / 1 |", summary)
                save_json(state / "observations/gameplay.json", self.result(status=1))
                self.assertEqual(collect(SimpleNamespace(state=directory)), 1)
                history = json.loads((state / "history/history.json").read_text())
                self.assertEqual(history["records"]["gameplay"]["status"], 1)
                save_json(state / "observations/gameplay.json", self.result())
                (state / "summary.md").unlink()
                self.assertEqual(collect(SimpleNamespace(state=directory)), 0)
                summary = (state / "summary.md").read_text(encoding="utf-8")
                self.assertIn("| 1 | 1 | 1 / 1 |", summary)
                self.assertNotIn("Coverage issues", summary)
                save_json(catalog, [dict(name="gameplay"), dict(name="missing_from_plan")])
                self.assertEqual(collect(SimpleNamespace(state=directory)), 1)
                self.assertFalse(json.loads((state / "history/history.json").read_text())["complete"])


if __name__ == "__main__":
    unittest.main()
