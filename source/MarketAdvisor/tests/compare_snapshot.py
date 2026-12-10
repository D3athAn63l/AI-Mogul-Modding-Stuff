"""Compare a live snapshot with two paused, game-written disposable captures."""

import gzip
import json
import math
from pathlib import Path
import sys


def read_world(path):
    opener = gzip.open if path.read_bytes()[:2] == b"\x1f\x8b" else open
    with opener(path, "rt", encoding="utf-8") as stream:
        header = json.loads(stream.readline())
        world = json.loads(stream.readline()) if header.get("parts") else header.get("payload", header)
        return json.loads(world) if isinstance(world, str) else world


def equivalent(observed, expected, field):
    if isinstance(expected, float):
        assert observed is not None and math.isclose(observed, expected, rel_tol=1e-10, abs_tol=1e-10), field
    else:
        assert observed == expected, field


def compare_fields(observed, native, fields):
    for observed_key, native_key in fields.items():
        equivalent(observed[observed_key], native[native_key], observed_key)


live = json.loads(Path(sys.argv[1]).read_bytes())
before, after = map(read_world, map(Path, sys.argv[2:]))
assert before == after, "Paused native world changed during observation."
assert live["State"] == "Live" and live["Tick"] == before["tick"]
player = next(c for c in before["companies"] if c["id"] == live["PlayerId"])
assert live["PlayerName"] in (player["nameEn"], player["nameZh"])
compare_fields(live["Finance"], player, {"Cash": "cash", "MonthRevenue": "revenueMonth",
    "MonthCost": "costMonth", "LastMonthRevenue": "lastMonthRevenue", "LastMonthCost": "lastMonthCost",
    "CustomerRevenue": "customerRevenueMonth"})
if live["Finance"]["SubscriptionRevenue"] is not None:
    equivalent(live["Finance"]["SubscriptionRevenue"] + live["Finance"]["ApiRevenue"],
               player["customerRevenueMonth"], "Revenue breakdown reconciliation")
player_models = {m["Id"]: m for m in live["Models"] if m["CompanyId"] == player["id"]}
assert set(player_models) == {m["id"] for m in player["models"]}
benchmark_count = 0
for native in player["models"]:
    observed = player_models[native["id"]]
    compare_fields(observed, native, {"Name": "name", "Kind": "kind", "Status": "status",
        "ParametersB": "parametersB", "ActiveParametersB": "activeParametersB",
        "MaxContext": "maxContext", "InstructionFollowing": "instructionFollowing",
        "Reasoning": "reasoning", "Multimodal": "multimodal"})
    assert len(observed["Abilities"]) == len(native["abilities"] or [])
    for a, b in zip(observed["Abilities"], native["abilities"] or []):
        equivalent(a, b, "Ability")
    for field, evaluator in (("MetricRuler", "liangchi"), ("TaskGauge", "taskgauge")):
        records = [e for e in native["evaluations"] or [] if e["published"] and e["evaluatorId"] == evaluator]
        expected = max(records, key=lambda e: e["doneAt"])["score"] if records else None
        equivalent(observed[field], expected, field)
        benchmark_count += expected is not None
    if native["api"]:
        compare_fields(observed["Api"], native["api"], {"Enabled": "enabled", "PrivateEnabled": "privateEnabled",
            "Price": "pricePerM", "MaxMPerTick": "maxMPerTick", "ContractMonths": "contractMonths"})
plans = {p["Id"]: p for p in live["Plans"] if p["CompanyId"] == player["id"]}
assert set(plans) == {p["id"] for p in player["plans"]}
for native in player["plans"]:
    observed = plans[native["id"]]
    compare_fields(observed, native, {"Closing": "closing", "HasPending": "hasPending"})
    compare_fields(observed, native["terms"], {"Name": "name", "Price": "monthlyPrice", "Quota": "monthlyQuotaM",
        "Billing": "billing", "Accepting": "accepting"})
    equivalent(observed["Worth"], native["worthShare"], "Worth")
    assert [m["ModelId"] for m in observed["Items"]] == [m["modelId"] for m in native["terms"]["models"]]
allocations = [a for a in live["Allocations"] if a["CompanyId"] == player["id"]]
assert len(allocations) == len(player["deployments"])
for observed, native in zip(allocations, player["deployments"]):
    compare_fields(observed, native, {"ModelId": "modelId", "HardwarePoolId": "poolId", "Api": "api",
        "Nodes": "nodes", "Bits": "bits", "ReasoningLevel": "reasoningLevel", "Capacity": "capacityM",
        "Requested": "requestedM", "Served": "servedM", "Carry": "carryM",
        "TokensPerSecond": "tokensPerSec", "ResponseSeconds": "answerSec"})
contracts = {c["id"]: c for c in before["contracts"] if c["company"] == player["index"] and c["expiryAt"] > before["tick"]}
assert set(contracts) == {c["Id"] for c in live["Contracts"]}
for observed in live["Contracts"]:
    compare_fields(observed, contracts[observed["Id"]], {"ModelId": "modelId", "Kind": "kind",
        "Price": "apiPrice", "Share": "share", "ExpiryTick": "expiryAt", "Private": "isPrivate",
        "ServiceRatio": "lastServiceRatio"})
print("PASS paused world payloads identical")
print(f"PASS financial totals, {len(player_models)} models, {benchmark_count} published benchmark values, "
      f"{len(plans)} plans, {len(allocations)} allocations and {len(contracts)} active contract values")
