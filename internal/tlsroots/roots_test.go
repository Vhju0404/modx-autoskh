package tlsroots

import (
	"testing"
	"time"
)

func TestPoolLoadsEmbeddedMozillaBundle(t *testing.T) {
	if len(mozillaPEM) < 50_000 {
		t.Fatalf("embedded cacert.pem too small: %d bytes", len(mozillaPEM))
	}
	p := Pool()
	if p == nil {
		t.Fatal("expected non-nil CertPool")
	}
	cli := NewHTTPClient(5 * time.Second)
	if cli == nil || cli.Transport == nil {
		t.Fatal("expected non-nil HTTP client transport")
	}
}
