// 日本郵便の郵便番号データ（utf_ken_all.csv）から、同梱用の「郵便番号 TAB 住所」の gzip を作る。
// 使い方:
//   https://www.post.japanpost.jp/service/search/zipcode/download/utf-zip.html から utf_ken_all.zip を取得して展開し、
//   node tools/build-postal-data.js <utf_ken_all.csv のパス>
const fs = require('fs');
const path = require('path');
const zlib = require('zlib');

const source = process.argv[2];
if (!source) {
  throw new Error('utf_ken_all.csv のパスを指定してください。');
}

const output = path.join(__dirname, '../src/BusinessCore.Infrastructure/Addresses/postal-codes.tsv.gz');

// 町域欄には、住所として使えない説明文が入ることがある。
function cleanTown(town) {
  if (town === '以下に掲載がない場合' || /の次に番地がくる場合$/.test(town) || (/一円$/.test(town) && town !== '一円')) {
    return '';
  }

  const cut = town.replace(/（.*$/, '');
  return /[、～〜）]/.test(cut) ? '' : cut;
}

const entries = new Map();
for (const line of fs.readFileSync(source, 'utf8').split(/\r?\n/)) {
  if (!line) continue;
  const f = line.split(',').map(v => v.replace(/^"|"$/g, ''));
  const [code, prefecture, city, town] = [f[2], f[6], f[7], cleanTown(f[8])];
  const e = entries.get(code) || { prefectures: new Set(), cities: new Set(), towns: new Set() };
  e.prefectures.add(prefecture);
  e.cities.add(city);
  e.towns.add(town);
  entries.set(code, e);
}

// 1つの郵便番号に複数の町域や市区町村がある場合は、共通する部分までにする。
const one = set => (set.size === 1 ? [...set][0] : null);
const rows = [...entries.keys()].sort().flatMap(code => {
  const e = entries.get(code);
  const prefecture = one(e.prefectures);
  // 1つの郵便番号が複数の都道府県にまたがる場合は、住所を決められないので入れない（"null" という住所にしない）。
  if (prefecture === null) {
    return [];
  }

  const city = one(e.cities);
  const address = prefecture + (city === null ? '' : city + (one(e.towns) ?? ''));
  return [`${code}\t${address}`];
});

fs.mkdirSync(path.dirname(output), { recursive: true });
fs.writeFileSync(output, zlib.gzipSync(rows.join('\n'), { level: 9 }));
console.log(`${rows.length} 件 → ${output}（${fs.statSync(output).size} bytes）`);
