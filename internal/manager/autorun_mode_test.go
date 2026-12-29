package manager

import (
	"hteam/modx-autoskh/internal/model"
	"hteam/modx-autoskh/internal/protocol"
	"hteam/modx-autoskh/internal/store"
	"strings"
	"testing"
)

func TestAutoRunModeAndCleanDefaults(t *testing.T) {
	st, err := store.New(t.TempDir())
	if err != nil {
		t.Fatalf("store.New: %v", err)
	}
	cfg := st.GetSettings()
	if !strings.HasSuffix(strings.ToLower(cfg.GameExePath), "nro-client.exe") {
		t.Fatalf("expected nro-client.exe default, got %q", cfg.GameExePath)
	}

	mgr := New(st, nil)
	defer mgr.Stop()

	mgr.SetAutoRunningWithMode(true, "headless")
	if !mgr.IsAutoRunning() || mgr.AutoRunMode() != "headless" {
		t.Fatalf("expected headless autorun, got on=%v mode=%q", mgr.IsAutoRunning(), mgr.AutoRunMode())
	}
	if sum := mgr.GetSummary(); sum.AutoRunMode != "headless" {
		t.Fatalf("summary auto_run_mode mismatch: %q", sum.AutoRunMode)
	}

	mgr.SetAutoRunningWithMode(true, "visible")
	if mgr.AutoRunMode() != "visible" {
		t.Fatalf("expected visible mode, got %q", mgr.AutoRunMode())
	}

	mgr.SetAutoRunningWithMode(false, "")
	if mgr.IsAutoRunning() || mgr.AutoRunMode() != "" {
		t.Fatalf("expected stopped autorun, got on=%v mode=%q", mgr.IsAutoRunning(), mgr.AutoRunMode())
	}
}

func TestPreWorldZeroTelemetryDoesNotWipeSavedStats(t *testing.T) {
	st, err := store.New(t.TempDir())
	if err != nil {
		t.Fatal(err)
	}
	if err := st.UpdateAccount(model.Account{ID: "acc_guard", Username: "u_guard", Password: "p1", ServerID: "sv7", ProfileID: "prof_free"}); err != nil {
		t.Fatal(err)
	}
	mgr := New(st, nil)
	defer mgr.Stop()

	mgr.handleTelemetry("acc_guard", protocol.TelemetryPayload{
		CharName: "hero", Power: 50_000_000, Gold: 12_345_678, Gem: 40, BagUsed: 5, BagMax: 20, BoxUsed: 2, BoxMax: 20, LootReady: true,
	})
	// Pre-world frame with BagMax=0 & BoxMax=0 & LootReady=false must NOT zero out Power/Gold/Gem/Bag/Box
	mgr.handleTelemetry("acc_guard", protocol.TelemetryPayload{
		FSMState: "LOGIN", StatusText: "Đang kết nối lại...",
	})
	rows := mgr.GetAccountRows()
	if len(rows) != 1 || rows[0].Runtime.Power != 50_000_000 || rows[0].Runtime.Gold != 12_345_678 || rows[0].Runtime.BagMax != 20 {
		t.Fatalf("pre-world zero telemetry overwrote stats: %+v", rows)
	}
}
