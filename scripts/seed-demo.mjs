#!/usr/bin/env node
// Fills a freshly started ERP API with demo data through its HTTP API, so document numbers, stock
// movements and journals come from the app's own business rules. No dependencies (Node 20+).
//
//   API_URL=http://localhost:8080 DEMO_USERNAME=demo@erp.dev DEMO_PASSWORD=demo1234 node scripts/seed-demo.mjs
//
// The API must have started with Demo__Username/Demo__Password (it creates the demo user and sets
// DATA_START_DATE to the first day of the month two months ago). Exits early if customers already exist.
// Restart the API afterwards: on start it links the demo mobile logins (penjual@, gudang@, pelanggan@erp.dev)
// to SLS-RIZKI, GDG-AGUS and GR-MAKMUR (Domain/Services/DemoSeed.cs).

const API = (process.env.API_URL ?? 'http://localhost:8080').replace(/\/$/, '');
const USERNAME = process.env.DEMO_USERNAME ?? 'demo@erp.dev';
const PASSWORD = process.env.DEMO_PASSWORD ?? 'demo1234';

// ---------- demo data (fictional) ----------

const COAS = [ // codes the posting job maps through SystemParameter (INVENTORY_COA, AR_COA, ...)
  ['112001', 'Piutang Usaha', 2], ['114004', 'PPN Masukan', 4], ['116001', 'Persediaan Barang Dagang', 3],
  ['116003', 'Persediaan Dalam Perjalanan', 3], ['174100', 'Akun Silang', 8], ['175500', 'Saldo Awal', 8],
  ['211001', 'Hutang Usaha', 9], ['211008', 'Hutang Belum Ditagih', 9], ['213006', 'PPN Keluaran', 10],
  ['320001', 'Laba Ditahan', 12], ['411001', 'Penjualan', 13], ['421001', 'Diskon Penjualan', 13],
  ['431001', 'Retur Penjualan', 13], ['511001', 'Harga Pokok Penjualan', 14],
  ['711005', 'Pendapatan Penyesuaian Stok', 17], ['811007', 'Beban Penyesuaian Stok', 16],
  ['111001', 'Kas Penjualan Lapangan', 1], ['111002', 'Bank BCA', 1], // cash and bank: mobile payment methods post to these
  ['612001', 'Beban Transportasi', 15, true], ['612002', 'Beban Makan & Parkir', 15, true], // true = salesman cost accounts in the mobile app
];

const WAREHOUSES = [
  { initial: 'GDG-JKT', name: 'Gudang Jakarta', address: 'Jl. Industri Raya 12, Cakung, Jakarta Timur', phone: '021-4600123', isDefault: true },
  { initial: 'GDG-SBY', name: 'Gudang Surabaya', address: 'Jl. Rungkut Industri 5, Surabaya', phone: '031-8470321', isDefault: false },
];

const UOMS = [ // base unit first; the second row means "<conversion> base units = 1 carton"
  { initial: 'PCS-DUS', description: 'Pcs / Dus isi 24', base: 'PCS', carton: 'DUS', perCarton: 24 },
  { initial: 'BTL-KRT', description: 'Botol / Karton isi 12', base: 'BTL', carton: 'KRT', perCarton: 12 },
];

const GROUPS = [{ initial: 'GRP-MNM', name: 'Minuman' }, { initial: 'GRP-MKN', name: 'Makanan' }];

const CATEGORIES = [
  { initial: 'CAT-KOPI', name: 'Kopi', group: 'GRP-MNM' },
  { initial: 'CAT-TEH', name: 'Teh', group: 'GRP-MNM' },
  { initial: 'CAT-MNMR', name: 'Minuman Ringan', group: 'GRP-MNM' },
  { initial: 'CAT-SNACK', name: 'Makanan Ringan', group: 'GRP-MKN' },
  { initial: 'CAT-MIE', name: 'Mie Instan', group: 'GRP-MKN' },
];

// buy = price per carton from the supplier, sell = price per base unit to customers (IDR)
const ITEMS = [
  { initial: 'KOPI-250', name: 'Kopi Bubuk Robusta 250g', category: 'CAT-KOPI', uom: 'PCS-DUS', buy: 840000, sell: 42000 },
  { initial: 'KOPI-SCH', name: 'Kopi Susu Sachet 10x25g', category: 'CAT-KOPI', uom: 'PCS-DUS', buy: 360000, sell: 18500 },
  { initial: 'KOPI-ARB', name: 'Kopi Biji Arabika 500g', category: 'CAT-KOPI', uom: 'PCS-DUS', buy: 2160000, sell: 115000 },
  { initial: 'TEH-CLP', name: 'Teh Celup Melati 25s', category: 'CAT-TEH', uom: 'PCS-DUS', buy: 192000, sell: 10500 },
  { initial: 'TEH-BTL', name: 'Teh Manis Botol 350ml', category: 'CAT-TEH', uom: 'BTL-KRT', buy: 48000, sell: 5500 },
  { initial: 'AIR-600', name: 'Air Mineral 600ml', category: 'CAT-MNMR', uom: 'BTL-KRT', buy: 30000, sell: 3500 },
  { initial: 'SODA-330', name: 'Minuman Soda Kaleng 330ml', category: 'CAT-MNMR', uom: 'BTL-KRT', buy: 72000, sell: 8000 },
  { initial: 'KRP-SNG', name: 'Keripik Singkong Balado 200g', category: 'CAT-SNACK', uom: 'PCS-DUS', buy: 288000, sell: 16000 },
  { initial: 'BSK-COK', name: 'Biskuit Cokelat 150g', category: 'CAT-SNACK', uom: 'PCS-DUS', buy: 216000, sell: 12500 },
  { initial: 'KCG-MDE', name: 'Kacang Mede Panggang 250g', category: 'CAT-SNACK', uom: 'PCS-DUS', buy: 1080000, sell: 58000 },
  { initial: 'MIE-GRG', name: 'Mie Goreng Instan 85g', category: 'CAT-MIE', uom: 'PCS-DUS', buy: 72000, sell: 3800 },
  { initial: 'MIE-KAB', name: 'Mie Kuah Ayam Bawang 75g', category: 'CAT-MIE', uom: 'PCS-DUS', buy: 69600, sell: 3700 },
];

const PAYMENT_TERMS = [{ initial: 'TUNAI', name: 'Tunai', due: 0 }, { initial: 'NET14', name: 'Net 14 Hari', due: 14 }, { initial: 'NET30', name: 'Net 30 Hari', due: 30 }];
const CUSTOMER_TYPES = [{ initial: 'RETAIL', name: 'Toko Retail' }, { initial: 'GROSIR', name: 'Grosir' }, { initial: 'HOREKA', name: 'Hotel, Restoran & Kafe' }];

const CUSTOMERS = [
  { initial: 'TK-BERKAH', name: 'Toko Berkah Jaya', type: 'RETAIL', term: 'TUNAI', address: 'Jl. Pemuda 21, Rawamangun, Jakarta Timur', contact: 'Ibu Sari', phone: '021-4751120' },
  { initial: 'MM-SENTOSA', name: 'Minimarket Sentosa', type: 'RETAIL', term: 'NET14', address: 'Jl. Kemang Raya 8, Jakarta Selatan', contact: 'Pak Hendra', phone: '021-7198832' },
  { initial: 'GR-MAKMUR', name: 'UD Grosir Makmur', type: 'GROSIR', term: 'NET30', address: 'Jl. Pasar Pagi 45, Jakarta Barat', contact: 'Pak Liong', phone: '021-6904417' },
  { initial: 'GR-SUMBER', name: 'CV Sumber Rejeki', type: 'GROSIR', term: 'NET30', address: 'Jl. Kapasan 102, Surabaya', contact: 'Ibu Wati', phone: '031-3711905' },
  { initial: 'KF-SENJA', name: 'Kafe Senja Kopi', type: 'HOREKA', term: 'NET14', address: 'Jl. Tebet Raya 33, Jakarta Selatan', contact: 'Mas Dimas', phone: '0812-8840-2211' },
  { initial: 'HT-NUSA', name: 'Hotel Nusa Indah', type: 'HOREKA', term: 'NET30', address: 'Jl. Embong Malang 17, Surabaya', contact: 'Ibu Ratna (Purchasing)', phone: '031-5321780' },
  { initial: 'TK-ANEKA', name: 'Toko Aneka Rasa', type: 'RETAIL', term: 'TUNAI', address: 'Jl. Darmo Permai 4, Surabaya', contact: 'Pak Yusuf', phone: '031-7342218' },
  { initial: 'RM-PADANG', name: 'RM Padang Sederhana Rasa', type: 'HOREKA', term: 'NET14', address: 'Jl. Margonda Raya 210, Depok', contact: 'Uda Rizal', phone: '021-7787301' },
];

const SUPPLIERS = [
  { initial: 'SP-KOPI', name: 'PT Kopi Nusantara Abadi', address1: 'Jl. Raya Bogor Km 28, Jakarta Timur', phone: '021-8710055', email: 'sales@kopinusantara.example' },
  { initial: 'SP-SNACK', name: 'PT Sumber Snack Makmur', address1: 'Kawasan Industri Jababeka II, Cikarang', phone: '021-8935120', email: 'order@sumbersnack.example' },
  { initial: 'SP-TIRTA', name: 'CV Tirta Segar', address1: 'Jl. Raya Pandaan 77, Pasuruan', phone: '0343-631240', email: 'cs@tirtasegar.example' },
  { initial: 'SP-MIE', name: 'PT Mie Sejahtera Pangan', address1: 'Jl. Gatot Subroto 160, Tangerang', phone: '021-5523904', email: 'distribusi@miesejahtera.example' },
];

const EMPLOYEES = [
  { initial: 'SLS-RIZKI', firstName: 'Rizki', lastName: 'Pratama', type: 2, sex: true, warehouse: 'GDG-JKT' },
  { initial: 'SLS-DEWI', firstName: 'Dewi', lastName: 'Lestari', type: 2, sex: false, warehouse: 'GDG-SBY' },
  { initial: 'GDG-AGUS', firstName: 'Agus', lastName: 'Santoso', type: 4, sex: true, warehouse: 'GDG-JKT' },
  { initial: 'DRV-BUDI', firstName: 'Budi', lastName: 'Hartono', type: 3, sex: true, warehouse: 'GDG-JKT' },
];

// Opening stock in base units (PCS/BTL), dated the day before DATA_START_DATE
const OPENING_STOCK = {
  'GDG-JKT': { 'KOPI-250': 480, 'KOPI-SCH': 720, 'KOPI-ARB': 96, 'TEH-CLP': 480, 'TEH-BTL': 600, 'AIR-600': 1200, 'SODA-330': 480, 'KRP-SNG': 360, 'BSK-COK': 480, 'KCG-MDE': 120, 'MIE-GRG': 1440, 'MIE-KAB': 1200 },
  'GDG-SBY': { 'KOPI-250': 240, 'KOPI-SCH': 360, 'TEH-CLP': 240, 'TEH-BTL': 360, 'AIR-600': 600, 'KRP-SNG': 240, 'BSK-COK': 240, 'MIE-GRG': 960, 'MIE-KAB': 720 },
};

// at = position in the demo period (0 = DATA_START_DATE, 1 = today); lines are cartons for POs, base units for SOs
const PURCHASE_ORDERS = [
  { at: 0.05, supplier: 'SP-KOPI', warehouse: 'GDG-JKT', lines: { 'KOPI-250': 10, 'KOPI-SCH': 15, 'KOPI-ARB': 2 }, upTo: 'invoice' },
  { at: 0.15, supplier: 'SP-MIE', warehouse: 'GDG-JKT', lines: { 'MIE-GRG': 40, 'MIE-KAB': 30 }, upTo: 'invoice' },
  { at: 0.3, supplier: 'SP-TIRTA', warehouse: 'GDG-SBY', lines: { 'AIR-600': 50, 'TEH-BTL': 30 }, upTo: 'invoice' },
  { at: 0.5, supplier: 'SP-SNACK', warehouse: 'GDG-JKT', lines: { 'KRP-SNG': 12, 'BSK-COK': 15, 'KCG-MDE': 4 }, upTo: 'invoice' },
  { at: 0.75, supplier: 'SP-SNACK', warehouse: 'GDG-SBY', lines: { 'KRP-SNG': 8, 'BSK-COK': 8 }, upTo: 'receive' },
  { at: 0.95, supplier: 'SP-KOPI', warehouse: 'GDG-SBY', lines: { 'KOPI-250': 6, 'KOPI-SCH': 10 }, upTo: 'order', approve: false },
  { at: 0.97, supplier: 'SP-MIE', warehouse: 'GDG-JKT', lines: { 'MIE-GRG': 20, 'MIE-KAB': 15 }, upTo: 'order' }, // for the mobile warehouse app to receive
];

const SALES_ORDERS = [
  { at: 0.04, customer: 'GR-MAKMUR', warehouse: 'GDG-JKT', salesman: 'SLS-RIZKI', lines: { 'MIE-GRG': 480, 'MIE-KAB': 360, 'AIR-600': 240 }, upTo: 'invoice' },
  { at: 0.1, customer: 'KF-SENJA', warehouse: 'GDG-JKT', salesman: 'SLS-RIZKI', lines: { 'KOPI-ARB': 12, 'KOPI-250': 24 }, upTo: 'invoice' },
  { at: 0.18, customer: 'GR-SUMBER', warehouse: 'GDG-SBY', salesman: 'SLS-DEWI', lines: { 'MIE-GRG': 360, 'TEH-BTL': 120, 'BSK-COK': 72 }, upTo: 'invoice' },
  { at: 0.26, customer: 'TK-BERKAH', warehouse: 'GDG-JKT', salesman: 'SLS-RIZKI', lines: { 'KOPI-SCH': 48, 'TEH-CLP': 48, 'KRP-SNG': 24 }, upTo: 'invoice' },
  { at: 0.35, customer: 'HT-NUSA', warehouse: 'GDG-SBY', salesman: 'SLS-DEWI', lines: { 'KOPI-250': 36, 'TEH-CLP': 72, 'AIR-600': 240 }, upTo: 'invoice' },
  { at: 0.44, customer: 'MM-SENTOSA', warehouse: 'GDG-JKT', salesman: 'SLS-RIZKI', lines: { 'SODA-330': 96, 'BSK-COK': 48, 'KRP-SNG': 48, 'AIR-600': 120 }, upTo: 'invoice' },
  { at: 0.52, customer: 'RM-PADANG', warehouse: 'GDG-JKT', salesman: 'SLS-RIZKI', lines: { 'TEH-BTL': 120, 'AIR-600': 240 }, upTo: 'invoice' },
  { at: 0.61, customer: 'TK-ANEKA', warehouse: 'GDG-SBY', salesman: 'SLS-DEWI', lines: { 'KRP-SNG': 36, 'MIE-KAB': 120, 'KOPI-SCH': 24 }, upTo: 'invoice' },
  { at: 0.7, customer: 'GR-MAKMUR', warehouse: 'GDG-JKT', salesman: 'SLS-RIZKI', lines: { 'MIE-GRG': 600, 'MIE-KAB': 480 }, upTo: 'invoice' },
  { at: 0.8, customer: 'KF-SENJA', warehouse: 'GDG-JKT', salesman: 'SLS-RIZKI', lines: { 'KOPI-ARB': 12, 'KCG-MDE': 24 }, upTo: 'delivery' },
  { at: 0.88, customer: 'GR-SUMBER', warehouse: 'GDG-SBY', salesman: 'SLS-DEWI', lines: { 'MIE-GRG': 240, 'AIR-600': 120 }, upTo: 'delivery', approve: false },
  { at: 0.97, customer: 'MM-SENTOSA', warehouse: 'GDG-JKT', salesman: 'SLS-RIZKI', lines: { 'KOPI-250': 24, 'TEH-CLP': 24 }, upTo: 'order', approve: false },
];

const TAX_IN_10 = 2; // seeded General.Tax ids
const TAX_OUT_10 = 4;
const SUPPLIER_TYPE = 1; // seeded "DISTRIBUTOR"
const ACTION = { approvePO: 15, approveReceive: 16, approvePI: 17, approveSO: 20, approveDO: 21, approveSI: 22 };

// ---------- HTTP ----------

let token;

async function call(method, path, body) {
  const res = await fetch(API + path, {
    method,
    headers: { 'Content-Type': 'application/json', ...(token && { Authorization: `Bearer ${token}` }) },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  const text = await res.text();
  const json = text ? JSON.parse(text) : null;
  // Business errors come back as HTTP 200 with success:false and an Indonesian message.
  if (!res.ok || json?.success === false)
    throw new Error(`${method} ${path} -> ${res.status} ${json?.message ?? JSON.stringify(json?.errors ?? text).slice(0, 400)}`);
  return json;
}

const post = (path, body) => call('POST', path, body);
const get = (path, query = {}) => {
  const qs = new URLSearchParams(Object.entries(query).map(([k, v]) => [k, typeof v === 'string' ? v : JSON.stringify(v)]));
  return call('GET', qs.size ? `${path}?${qs}` : path);
};
const rows = json => json?.tableData ?? json ?? [];
const index = (list, key) => Object.fromEntries(rows(list).map(r => [r[key], r]));

// ---------- dates (Asia/Jakarta, same clock as the API) ----------

const today = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Jakarta' }).format(new Date());
const addDays = (iso, n) => new Date(Date.parse(iso) + n * 864e5).toISOString().slice(0, 10);
const min = (a, b) => (a < b ? a : b);
const monthStart = iso => `${iso.slice(0, 7)}-01`;

// ---------- steps ----------

async function main() {
  token = (await post('/auth/login', { username: USERNAME, password: PASSWORD })).accessToken;

  if (rows(await get('/customer/lists')).length > 0) {
    console.log('Customers already exist, so the demo data is already seeded. Nothing to do.');
    return;
  }

  const params = rows(await get('/system-parameter/lists', { codes: ['DATA_START_DATE'] }));
  const dataStart = String(params.find(p => p.code === 'DATA_START_DATE')?.value ?? '').slice(0, 10);
  if (!/^\d{4}-\d{2}-\d{2}$/.test(dataStart) || dataStart > today)
    throw new Error(`DATA_START_DATE is '${dataStart}'. Start the API with Demo__Username set on a fresh database.`);
  const span = (Date.parse(today) - Date.parse(dataStart)) / 864e5;
  const dateAt = at => min(addDays(dataStart, Math.round(at * span)), today);
  console.log(`Seeding ${API}: data from ${dataStart} to ${today}`);

  // Masters
  for (const [code, name, typeId, showInMobile = false] of COAS) await post('/coa', { code, name, typeId, parentId: null, showInMobile });
  // Mobile app: how a salesman takes payment, and the sales areas a new customer is filed under.
  await post('/mobile-payment-method', { name: 'Tunai', coaCode: '111001', seq: 1, isActive: true });
  await post('/mobile-payment-method', { name: 'Transfer Bank', coaCode: '111002', seq: 2, isActive: true });
  await post('/area', { initial: 'JKT', name: 'DKI Jakarta', parentId: null, deep: 1, lineage: 'JKT' });
  const jktId = rows(await get('/area')).find((a) => a.initial === 'JKT').id;
  for (const [initial, name] of [['JKT-TIM', 'Jakarta Timur'], ['JKT-BAR', 'Jakarta Barat'], ['JKT-SEL', 'Jakarta Selatan']])
    await post('/area', { initial, name, parentId: jktId, deep: 2, lineage: `JKT\\${initial}` });

  for (const w of WAREHOUSES) await post('/warehouse', w);
  const warehouses = index(await get('/warehouse/lists'), 'initial');

  for (const u of UOMS)
    await post('/uom', {
      initial: u.initial, description: u.description, baseUnit: u.base,
      details: [
        { unitToConvert: u.base, unitEquivalent: u.base, conversion: 1, isBaseUnit: true, seq: 1 },
        { unitToConvert: u.base, unitEquivalent: u.carton, conversion: u.perCarton, isBaseUnit: false, seq: 2 },
      ],
    });
  const uoms = index(await get('/uom/lists'), 'initial');
  for (const u of UOMS) {
    const conv = rows(await get('/uom/item', { uomId: String(uoms[u.initial].id) }));
    u.id = uoms[u.initial].id;
    u.baseUnitId = conv.find(c => c.seq === 1).id;
    u.cartonUnitId = conv.find(c => c.seq === 2).id;
  }
  const uomOf = Object.fromEntries(UOMS.map(u => [u.initial, u]));

  for (const g of GROUPS) await post('/item-group', { ...g, itemDetails: [] });
  const groups = index(await get('/item-group/lists'), 'initial');
  for (const c of CATEGORIES)
    await post('/item-category', { initial: c.initial, name: c.name, parentId: null, groupId: groups[c.group].id, deep: 1, seq: 0, lineage: `${c.initial}\\` });
  const categories = index(await get('/item-category/lists'), 'initial');

  for (const i of ITEMS) {
    const u = uomOf[i.uom];
    await post('/item', {
      initial: i.initial, name: i.name, description: i.name, categoryId: categories[i.category].id,
      uomId: u.id, uomBuyId: u.cartonUnitId, buyPrice: i.buy, uomSellId: u.baseUnitId, sellPrice: i.sell,
      purchaseTaxId: TAX_IN_10, salesTaxId: TAX_OUT_10,
    });
  }
  const items = index(await get('/item'), 'initial');
  // One live promotion so the mobile order screens show a discount: 5% off the first item until the end of the year.
  const promoItem = Object.values(items)[0];
  await post('/promo', {
    name: 'Diskon Akhir Tahun 5%', startDate: today, endDate: `${today.slice(0, 4)}-12-31`, applyTo: 1, coaCost: '421001', mark: 'A',
    content: `Diskon 5% untuk ${promoItem.name} sampai akhir tahun.`, subjectDetails: [],
    itemDetails: [{ id: -1, lineNo: 1, applyTo: 1, itemId: promoItem.id, promoType: 1, isPercentage: true, valuePercentage: 5, valueAmount: 0,
      isPromoWithBudget: false, budgetMaximumValue: 0, overBudgetAction: 0, promoTierList: [], multipleItem: [], applyToAllUnit: true, isMultiple: false }],
  });

  const terms = {};
  for (const t of PAYMENT_TERMS) terms[t.initial] = (await post('/payment-term', t)).data;
  const custTypes = {};
  for (const t of CUSTOMER_TYPES) custTypes[t.initial] = (await post('/customer-type', t)).data;

  const customers = {};
  for (const c of CUSTOMERS) {
    customers[c.initial] = {
      code: (await post('/customer', {
        initial: c.initial, name: c.name, typeId: custTypes[c.type], paymentTermId: terms[c.term], creditLimit: 0,
        isConsignee: false, mobileSignIn: false, billingAddressId: -1, shippingAddressId: -1,
        itemDetails: [{ id: -1, initial: 'UTAMA', address1: c.address, contactPerson: c.contact, phone: c.phone, isDefault: true }],
      })).data,
      typeId: custTypes[c.type],
      termId: terms[c.term],
    };
  }

  const suppliers = {};
  for (const s of SUPPLIERS) suppliers[s.initial] = (await post('/supplier', { ...s, typeId: SUPPLIER_TYPE })).data;

  const salesGroupId = (await post('/salesman-group', { initial: 'SG-UTAMA', name: 'Tim Penjualan Utama', supervisorId: 1 })).data;
  for (const e of EMPLOYEES)
    await post('/employee', {
      initial: e.initial, firstName: e.firstName, lastName: e.lastName, type: e.type, sex: e.sex, religion: 1,
      salesGroupId: e.type === 2 ? salesGroupId : null, warehouseCode: warehouses[e.warehouse].code,
      scheduleDetails: [], customerListDetails: [],
    });
  const employees = index(await get('/employee/lists'), 'initial');
  console.log('  masters done');

  // Opening stock
  for (const [wh, stock] of Object.entries(OPENING_STOCK))
    await post('/bb-stock', {
      date: addDays(dataStart, -1), warehouseCode: warehouses[wh].code, notes: 'Saldo awal persediaan',
      itemDetails: Object.entries(stock).map(([initial, qty], n) => {
        const item = ITEMS.find(i => i.initial === initial);
        const u = uomOf[item.uom];
        return { id: -(n + 1), itemId: items[initial].id, uomId: u.id, unitId: u.baseUnitId, qty, unitPrice: Math.round(item.buy / u.perCarton) };
      }),
    });
  console.log('  opening stock done');

  // Purchasing: order -> receive -> invoice. The server recomputes line amounts; the controller only
  // rejects non-positive nettPrice/total, so the client values just need to be sane.
  for (const po of PURCHASE_ORDERS) {
    const date = dateAt(po.at);
    const lines = Object.entries(po.lines).map(([initial, qty], n) => {
      const item = ITEMS.find(i => i.initial === initial);
      const nett = item.buy * 1.1;
      return {
        id: -(n + 1), itemId: items[initial].id, uomId: uomOf[item.uom].id, unitId: uomOf[item.uom].cartonUnitId, qty,
        unitPrice: item.buy, disc: 0, finalDiscHeader: 0, taxId: TAX_IN_10, taxAmount: item.buy * 0.1, exemptTaxAmount: 0,
        nettPrice: nett, total: qty * nett, dpp: item.buy,
      };
    });
    const total = lines.reduce((s, l) => s + l.total, 0);
    const poCode = (await post('/purchase-order', {
      date, supCode: suppliers[po.supplier], requestBy: employees['GDG-AGUS'].id, warehouseCode: warehouses[po.warehouse].code,
      currCode: 'IDR', rate: 1, shipmentFee: 0, handlingFee: 0, finalDiscPercent: 0, finalDisc: 0, includeTax: false,
      subTotal: total, taxAmount: 0, exemptTaxAmount: 0, total, dpp: total, itemDetails: lines,
    })).data;
    if (po.approve !== false) await post('/approval', [{ code: poCode, actionId: ACTION.approvePO }]);
    if (po.upTo === 'order') continue;

    const rcvDate = min(addDays(date, 2), today);
    const poLines = rows(await get('/purchase-order/item', { code: poCode, fullReceived: 'false' }));
    const rcvCode = (await post('/purchase-receive', {
      date: rcvDate, srcTrans: 1, transCode: poCode, refNo: `SJ-${poCode.slice(-5)}`, supCode: suppliers[po.supplier],
      receiveBy: employees['GDG-AGUS'].id, currCode: 'IDR', rate: 1, shipmentFee: 0, handlingFee: 0, includeTax: false,
      finalDiscPercent: 0, finalDisc: 0, subTotal: 0, taxAmount: 0, exemptTaxAmount: 0, total: 0, dpp: 0,
      itemDetails: poLines.map(l => ({
        transDetailId: l.id, itemId: l.itemId, uomId: l.uomId, unitId: l.unitId, qty: l.qty, unitPrice: l.unitPrice,
        disc: l.disc ?? 0, finalDiscHeader: l.finalDiscHeader ?? 0, taxId: l.taxId, taxAmount: l.taxAmount ?? 0,
        exemptTaxAmount: l.exemptTaxAmount ?? 0, nettPrice: l.nettPrice, total: l.total, dpp: l.dpp,
        warehouseCode: warehouses[po.warehouse].code, type: 0,
      })),
    })).data;
    await post('/approval', [{ code: rcvCode, actionId: ACTION.approveReceive }]);
    if (po.upTo === 'receive') continue;

    const invDate = min(addDays(rcvDate, 1), today);
    const receipts = rows(await get('/purchase-receive/un-invoice', { poCode }));
    const piCode = (await post('/purchase-invoice', {
      date: invDate, dueDate: addDays(invDate, 30), poCode, refNo: `INV/${po.supplier}/${poCode.slice(-5)}`,
      supCode: suppliers[po.supplier], currCode: 'IDR', total: receipts.reduce((s, r) => s + r.total, 0),
      details: receipts.map(r => ({
        rcvCode: r.code, shipmentFee: r.shipmentFee, handlingFee: r.handlingFee, subTotal: r.subTotal, finalDisc: r.finalDisc,
        taxAmount: r.taxAmount, exemptTaxAmount: r.exemptTaxAmount, total: r.total, dpp: r.dpp,
      })),
      memos: [],
    })).data;
    await post('/approval', [{ code: piCode, actionId: ACTION.approvePI }]);
  }
  console.log(`  ${PURCHASE_ORDERS.length} purchase orders done`);

  // Sales: order -> delivery -> invoice
  const rizkiInvoices = []; // for the mobile salesman visit route
  let openDelivery; // an approved delivery not yet invoiced, for the delivery plan
  for (const so of SALES_ORDERS) {
    const date = dateAt(so.at);
    const customer = customers[so.customer];
    const lines = Object.entries(so.lines).map(([initial, qty], n) => {
      const item = ITEMS.find(i => i.initial === initial);
      return {
        id: -(n + 1), itemId: items[initial].id, uomId: uomOf[item.uom].id, unitId: uomOf[item.uom].baseUnitId, qty,
        unitPrice: item.sell, disc: 0, finalDiscHeader: 0, taxId: TAX_OUT_10, taxAmount: item.sell * 0.1, exemptTaxAmount: 0,
        nettPrice: item.sell * 1.1, total: qty * item.sell * 1.1, dpp: item.sell, freeItemDetails: [], discountItemDetails: [],
      };
    });
    const total = lines.reduce((s, l) => s + l.total, 0);
    const soCode = (await post('/sales-order', {
      date, custCode: customer.code, custTypeId: customer.typeId, salesBy: employees[so.salesman].id, paymentTermId: customer.termId,
      warehouseCode: warehouses[so.warehouse].code, currCode: 'IDR', rate: 1, shipmentFee: 0, handlingFee: 0,
      finalDiscPercent: 0, finalDisc: 0, includeTax: false, subTotal: total, taxAmount: 0, exemptTaxAmount: 0, total, dpp: total,
      itemDetails: lines,
    })).data;
    if (so.approve !== false) await post('/approval', [{ code: soCode, actionId: ACTION.approveSO }]);
    if (so.upTo === 'order') continue;

    const dlvDate = min(addDays(date, 1), today);
    const soLines = rows(await get('/sales-order/item', { code: soCode, fullReceived: 'false' }));
    const doCode = (await post('/sales-delivery', {
      date: dlvDate, srcTrans: 1, transCode: soCode, custCode: customer.code, warehouseCode: warehouses[so.warehouse].code,
      shippedBy: employees['GDG-AGUS'].id, currCode: 'IDR', rate: 1, shipmentFee: 0, handlingFee: 0, includeTax: false,
      finalDiscPercent: 0, finalDisc: 0, subTotal: 0, taxAmount: 0, exemptTaxAmount: 0, total: 0, dpp: 0,
      itemDetails: soLines.map(l => ({
        soDetailId: l.id, itemId: l.itemId, uomId: l.uomId, unitId: l.unitId, qty: l.qty, unitPrice: l.unitPrice,
        disc: l.disc ?? 0, finalDiscHeader: l.finalDiscHeader ?? 0, taxId: l.taxId, taxAmount: l.taxAmount ?? 0,
        exemptTaxAmount: l.exemptTaxAmount ?? 0, nettPrice: l.nettPrice, total: l.total, dpp: l.dpp, freeItemDetails: [],
      })),
    })).data;
    if (so.approve !== false) await post('/approval', [{ code: doCode, actionId: ACTION.approveDO }]);
    if (so.upTo === 'delivery') {
      if (so.approve !== false && so.warehouse === 'GDG-JKT') openDelivery = doCode;
      continue;
    }

    const invDate = min(addDays(dlvDate, 1), today);
    const deliveries = rows(await get('/sales-delivery/un-invoice', { soCode }));
    const siCode = (await post('/sales-invoice', {
      date: invDate, dueDate: addDays(invDate, PAYMENT_TERMS.find(t => terms[t.initial] === customer.termId).due),
      soCode, custCode: customer.code, currCode: 'IDR', total: deliveries.reduce((s, d) => s + d.total, 0),
      details: deliveries.map(d => ({
        doCode: d.code, shipmentFee: d.shipmentFee, handlingFee: d.handlingFee, subTotal: d.subTotal, finalDisc: d.finalDisc,
        taxAmount: d.taxAmount, exemptTaxAmount: d.exemptTaxAmount, total: d.total, dpp: d.dpp,
      })),
      memos: [], salesDownPayments: [],
    })).data;
    await post('/approval', [{ code: siCode, actionId: ACTION.approveSI }]);
    if (so.salesman === 'SLS-RIZKI') rizkiInvoices.push(siCode);
  }
  console.log(`  ${SALES_ORDERS.length} sales orders done`);

  // Mobile app data for today: the salesman's visit route, a delivery plan and a stock transfer for the Jakarta warehouse.
  await post('/visit-order', {
    date: today, salesmanId: employees['SLS-RIZKI'].id, visitPlanCode: null, notes: 'Rute kunjungan hari ini',
    customerDetails: ['GR-MAKMUR', 'KF-SENJA', 'TK-BERKAH', 'MM-SENTOSA', 'RM-PADANG']
      .map((c, n) => ({ id: -(n + 1), custCode: customers[c].code, visited: false })),
    invoiceDetails: rizkiInvoices.map((invCode, n) => ({ id: -(n + 1), invCode, collecting: true, failCollect: false })),
  });
  const vehicleTypeId = (await post('/vehicle-type', { initial: 'BOX', name: 'Truk Box' })).data;
  const vehicleId = (await post('/vehicle', {
    vehicleNo: 'B 9123 KXT', typeId: vehicleTypeId, maxLoadVolume: 20, maxLoadWeight: 4000, driverId: employees['DRV-BUDI'].id,
  })).data;
  await post('/delivery-plan', {
    date: today, srcTrans: 1, vehicleId, driverId: employees['DRV-BUDI'].id, warehouseCode: warehouses['GDG-JKT'].code,
    totalVolume: 0, totalWeight: 0, totalVehicleVolume: 20, totalVehicleWeight: 4000, notes: 'Pengiriman pagi',
    itemDetails: [{ id: -1, transCode: openDelivery, srcTrans: 1, volume: 0, weight: 0, isFailShipment: false, failedSendAll: false, undeliveredItems: [] }],
  });
  await post('/transfer-stock', {
    date: today, type: 'OUT', warehouseCodeFrom: warehouses['GDG-JKT'].code, warehouseCodeTo: warehouses['GDG-SBY'].code,
    notes: 'Kirim stok ke Surabaya', isConsignee: false,
    itemDetails: ['AIR-600', 'MIE-GRG'].map((initial, n) => {
      const u = uomOf[ITEMS.find(i => i.initial === initial).uom];
      return { id: -(n + 1), lineNo: n + 1, itemId: items[initial].id, uomId: u.id, unitId: u.cartonUnitId, qty: 2 };
    }),
  });
  console.log('  mobile app data done');

  // Journals: the posting job rebuilds one month at a time, in order, starting with the opening-balance month.
  for (let month = monthStart(addDays(dataStart, -1)); month <= today; month = monthStart(addDays(month, 32))) {
    await post('/journal', { date: month });
    for (let waited = 0; ; waited += 2) {
      const state = await get('/journal/state'); // latest posting run of this user
      const status = String(state?.processDate ?? '').startsWith(month) ? String(state.status ?? '').toUpperCase() : 'QUEUED';
      if (status === 'FINISH') break;
      if (status === 'FAILED') throw new Error(`Posting ${month} failed: ${state?.notes ?? JSON.stringify(state)}`);
      if (waited > 300) throw new Error(`Posting ${month} still '${status}' after 5 minutes`);
      await new Promise(r => setTimeout(r, 2000));
    }
    console.log(`  journals posted for ${month.slice(0, 7)}`);
  }

  console.log('Demo data seeded.');
}

main().catch(err => {
  console.error(err.message);
  process.exit(1);
});
