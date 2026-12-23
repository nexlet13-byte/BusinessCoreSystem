package main

import (
	"bytes"
	"os"
	"path/filepath"
	"testing"
)

// 同梱のサンプルが、生成プログラムの出力と同じであること（サンプルだけを手で直したり、生成側だけを変えたりしていないか）。
func TestCommittedSampleMatchesGenerator(t *testing.T) {
	dir := t.TempDir()
	if err := write(dir); err != nil {
		t.Fatal(err)
	}
	for _, name := range []string{"nyuukin-meisai.txt", "customers.json"} {
		generated, err := os.ReadFile(filepath.Join(dir, name))
		if err != nil {
			t.Fatal(err)
		}
		committed, err := os.ReadFile(filepath.Join("..", "..", "sample", name))
		if err != nil {
			t.Fatal(err)
		}
		if !bytes.Equal(generated, committed) {
			t.Errorf("sample/%s が生成プログラムの出力と違います。`go run ./cmd/make-sample` で作り直してください", name)
		}
	}
}
