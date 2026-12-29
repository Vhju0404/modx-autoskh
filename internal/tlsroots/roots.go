package tlsroots

import (
	"crypto/tls"
	"crypto/x509"
	_ "embed"
	"net/http"
	"sync"
	"time"
)

//go:embed cacert.pem
var mozillaPEM []byte

var (
	once sync.Once
	pool *x509.CertPool
)

// Pool hợp nhất SystemCertPool + Mozilla Root CA (GTS Root R1/R4, ISRG Root X1...)
// giúp HTTPS ổn định tuyệt đối trên Windows 7 / Windows Server 2012 R2 có kho CA cũ.
func Pool() *x509.CertPool {
	once.Do(func() {
		p, err := x509.SystemCertPool()
		if err != nil || p == nil {
			p = x509.NewCertPool()
		}
		p.AppendCertsFromPEM(mozillaPEM)
		pool = p
	})
	return pool
}

// NewTransport tạo http.Transport dùng Pool() Root CA chuẩn Win 2012 R2+.
func NewTransport() *http.Transport {
	tr := http.DefaultTransport.(*http.Transport).Clone()
	tr.TLSClientConfig = &tls.Config{
		RootCAs:    Pool(),
		MinVersion: tls.VersionTLS12,
	}
	return tr
}

// NewHTTPClient tạo *http.Client chuẩn Win 2012 R2+ với timeout chỉ định.
func NewHTTPClient(timeout time.Duration) *http.Client {
	return &http.Client{
		Timeout:   timeout,
		Transport: NewTransport(),
	}
}
