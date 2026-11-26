import assert from "node:assert/strict";
import { test } from "node:test";

import { getSettlementExecutionState } from "../src/lib/settlementExecutionState.ts";

test("settlement execution state distinguishes matching from execution", () => {
    assert.equal(getSettlementExecutionState({
        retireeID: null,
        executedAt: null,
        executedByUserID: null,
        financialEntitlementID: null,
    }), "unmatched");

    assert.equal(getSettlementExecutionState({
        retireeID: 6981,
        executedAt: null,
        executedByUserID: null,
        financialEntitlementID: null,
    }), "pending");

    assert.equal(getSettlementExecutionState({
        retireeID: 6981,
        executedAt: "2026-11-19T12:00:00Z",
        executedByUserID: 1,
        financialEntitlementID: 13877,
    }), "executed");
});

test("settlement execution state flags partial and invalid execution facts", () => {
    assert.equal(getSettlementExecutionState({
        retireeID: 6981,
        executedAt: "2026-11-19T12:00:00Z",
        executedByUserID: null,
        financialEntitlementID: null,
    }), "incomplete");

    assert.equal(getSettlementExecutionState({
        retireeID: null,
        executedAt: "2026-11-19T12:00:00Z",
        executedByUserID: 1,
        financialEntitlementID: 13877,
    }), "incomplete");
});
