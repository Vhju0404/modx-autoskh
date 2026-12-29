package manager

import (
	"context"
	"encoding/base64"
	"sync"
	"testing"
	"time"

	"hteam/modx-autoskh/internal/captcha"
)

func TestCaptchaFeedbackLifecycle(t *testing.T) {
	orig := sendCaptchaFeedbackFn
	defer func() { sendCaptchaFeedbackFn = orig }()

	var mu sync.Mutex
	var got []captcha.FeedbackPayload
	done := make(chan struct{}, 8)
	sendCaptchaFeedbackFn = func(ctx context.Context, rawURL, apiKey string, fb captcha.FeedbackPayload) error {
		mu.Lock()
		got = append(got, fb)
		mu.Unlock()
		done <- struct{}{}
		return nil
	}

	m := &Manager{ctx: context.Background()}
	b1 := base64.StdEncoding.EncodeToString([]byte("png-img-1"))
	b2 := base64.StdEncoding.EncodeToString([]byte("png-img-2"))
	h1 := captcha.SHA256Base64Bytes(b1)
	h2 := captcha.SHA256Base64Bytes(b2)

	// 1. Same image retry must NOT fire false wrong
	m.recordCaptchaSolved("acc1", h1, "13579", b1, captcha.DefaultAPIURL, "ab_test")
	m.onNewCaptchaImageForFeedback("acc1", b1)
	select {
	case <-done:
		t.Fatal("same-image retry must not report wrong")
	case <-time.After(60 * time.Millisecond):
	}

	// 2. Replacement image with different SHA-256 -> fires ok:false automatically
	m.onNewCaptchaImageForFeedback("acc1", b2)
	select {
	case <-done:
	case <-time.After(2 * time.Second):
		t.Fatal("expected automatic wrong feedback on replacement image")
	}

	// 3. Explicit captcha_result ok -> fires ok:true once
	m.recordCaptchaSolved("acc1", h2, "97531", b2, captcha.DefaultAPIURL, "ab_test")
	m.reportCaptchaOutcome("acc1", true)
	select {
	case <-done:
	case <-time.After(2 * time.Second):
		t.Fatal("expected ok feedback on captcha_result ok")
	}

	// 4. Disconnect clears pending so late outcome is ignored
	m.recordCaptchaSolved("acc1", h1, "13579", b1, captcha.DefaultAPIURL, "ab_test")
	m.clearCaptchaFeedback("acc1")
	m.reportCaptchaOutcome("acc1", true)
	select {
	case <-done:
		t.Fatal("cleared pending must not send feedback")
	case <-time.After(60 * time.Millisecond):
	}

	mu.Lock()
	defer mu.Unlock()
	if len(got) != 2 || got[0].OK || got[0].SampleID != h1 || got[0].Predicted != "13579" || !got[1].OK || got[1].SampleID != h2 {
		t.Fatalf("unexpected feedback sequence: %+v", got)
	}
}
