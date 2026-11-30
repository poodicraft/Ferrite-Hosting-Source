// Hand-made pixel art drawn as SVG (and PNG for in-game server icons).

function tile(rows, n = 2) {
  const out = [];
  for (let y = 0; y < rows.length * n; y++) out.push(rows[y % rows.length].repeat(n));
  return out;
}

export const ARTS = {
  grass: {
    p: { G: "#5ec44a", g: "#4aa63a", h: "#8be06f", d: "#8b5a3c", D: "#6e452c", e: "#a5734f" },
    r: [
      "hGGGhGGGGgGGhGGG", "GGgGGGhGGGGGGgGG", "GGGGgGGGGgGhGGGG", "gGdGGGgGdGGGGdGg",
      "ddGddgdGdddgGddd", "dDddedddDdddeddD", "ddeddDdddeddddDd", "DdddddeddDdddedd",
      "ddDdddddddddDddd", "dedddDdeddDddddd", "ddddedddddddedDd", "dDdddddDdeddddde",
      "ddddeddddddDdddd", "edDddddeddddedDd", "ddddDddddeDddddd", "dddedddDdddddedd",
    ],
  },
  diamond: {
    p: { a: "#e8fffb", b: "#8ff5ea", c: "#42e3d3", d: "#1fb3a4", e: "#0f6f66" },
    r: [
      "................", "................", ".....eeeeee.....", "....eaabbcce....",
      "...eabbccccde...", "..eabcccccccde..", ".eeeeeeeeeeeeee.", ".ebbccccccccdde.",
      "..ebcccccccdde..", "...ebccccccde...", "....ebccccde....", ".....ebccde.....",
      "......ebde......", ".......ee.......", "................", "................",
    ],
  },
  sword: {
    p: { w: "#ffffff", a: "#42e3d3", b: "#7a4e2a", o: "#0d2d2a", y: "#e6c23a" },
    r: [
      "...............o", "..............ow", ".............owa", "............owao",
      "...........owao.", "..........owao..", ".........owao...", "...oo...owao....",
      "...oyo.owao.....", "....oyowao......", ".....oyyo.......", "....obbooo......",
      "...obbo.oyo.....", "..obbo...oo.....", ".obbo...........", ".oo.............",
    ],
  },
  pickaxe: {
    p: { a: "#42e3d3", A: "#1fb3a4", o: "#0d2d2a", b: "#7a4e2a" },
    r: [
      "................", "....oooooooo....", "..ooaaaaaaaaoo..", ".oaaAooooooAaao.",
      ".oaoo..obo..ooao", ".oo...obo.....oo", "......obo.......", ".....obo........",
      "....obo.........", "...obo..........", "..obo...........", ".obo............",
      "obo.............", "oo..............", "................", "................",
    ],
  },
  tnt: {
    p: { r: "#db3a2e", R: "#a8261d", w: "#f2f2f2", k: "#2b2b2b" },
    r: [
      "rrRrrRrrRrrRrrRr", "RrrRrrRrrRrrRrrR", "rrRrrRrrRrrRrrRr", "RrrRrrRrrRrrRrrR",
      "wwwwwwwwwwwwwwww", "wkkkwkwwkwkkkwww", "wwkwwkkwkwwkwwww", "wwkwwkwkkwwkwwww",
      "wwkwwkwwkwwkwwww", "wwwwwwwwwwwwwwww", "rrRrrRrrRrrRrrRr", "RrrRrrRrrRrrRrrR",
      "rrRrrRrrRrrRrrRr", "RrrRrrRrrRrrRrrR", "rrRrrRrrRrrRrrRr", "RrrRrrRrrRrrRrrR",
    ],
  },
  chest: {
    p: { o: "#3b2410", w: "#b0712f", W: "#8a531f", l: "#f0c64a", k: "#2a2a2a" },
    r: [
      "oooooooooooooooo", "owwwwwwwwwwwwwwo", "owWwwwwWwwwwWwwo", "owwwwwwwwwwwwwwo",
      "owwwwwwwwwwwwwwo", "ooooooollooooooo", "owwwwwwlkwwwwwwo", "owwwwwwllwwwwwwo",
      "owWwwwwwwwwWwwwo", "owwwwwwwwwwwwwwo", "owwwwWwwwwwwwwwo", "owwwwwwwwwwwwwwo",
      "owwWwwwwwwwwwWwo", "owwwwwwwwwwwwwwo", "owwwwwwwwwwwwwwo", "oooooooooooooooo",
    ],
  },
  heart: {
    p: { o: "#3a0000", r: "#ff3b3b", w: "#ffc2c2", R: "#c41e1e" },
    r: [
      "................", "..ooo......ooo..", ".orrro....orrro.", "orwrrro..orrrrro",
      "orwwrrroorrrrrro", "orwrrrrrrrrrrrro", "orrrrrrrrrrrrRro", ".orrrrrrrrrrRro.",
      "..orrrrrrrrRro..", "...orrrrrrRro...", "....orrrrRro....", ".....orrRro.....",
      "......oRro......", ".......oo.......", "................", "................",
    ],
  },
  cake: {
    p: { w: "#fafafa", s: "#dcdcdc", p: "#e83f4c", c: "#c27a43", C: "#8f4e29", o: "#4a2a12" },
    r: [
      "................", "................", ".....p.....p....", "....ppp...ppp...",
      "..oooooooooooo..", ".owwwwwwwwwwwwo.", ".owwwpwwwwwpwwo.", ".owswwswwswwsso.",
      ".occccccccccccco", ".occCccccCccccco", ".ocwwwwwwwwwwwco", ".occccccccccccco",
      ".occcCccccccCcco", ".occccccccccccco", "..oooooooooooooo", "................",
    ],
  },
  star: {
    p: { y: "#ffd23f", Y: "#ffeb99", o: "#a8690a" },
    r: [
      ".......oo.......", "......oYyo......", "......oYyo......", ".....oYyyyo.....",
      "oooooYyyyyyooooo", "oYYyyyyyyyyyyyyo", ".oyyyyyyyyyyyyo.", "..oyyyyyyyyyyo..",
      "...oyyyyyyyyo...", "...oyyyyyyyyo...", "..oyyyyooyyyyo..", "..oyyyo..oyyyo..",
      ".oyyo......oyyo.", ".ooo........ooo.", "................", "................",
    ],
  },
  potion: {
    p: { o: "#2b2140", k: "#8a5a2b", w: "#e7f6ff", p: "#c13cff", P: "#8c1fd1", h: "#f3c8ff" },
    r: [
      "......oooo......", "......okko......", ".......oo.......", "......owwo......",
      ".....ow..wo.....", "....ow....wo....", "...owpppppppo...", "..owpphppppppo..",
      "..ophhpppppppo..", "..opppppppppPo..", "..oppppppppPPo..", "...opppppPPPo...",
      "....oooooooo....", "................", "................", "................",
    ],
  },
  apple: {
    p: { o: "#4a0d0d", r: "#e2302a", R: "#b01e19", w: "#ffb0a8", d: "#5a3a1a", g: "#4caf3a" },
    r: [
      "........o.......", ".......od..gg...", ".......odgggo...", "....ooooddooo...",
      "...orrrrrrrrro..", "..orwwrrrrrrrRo.", "..orwrrrrrrrrRo.", "..orrrrrrrrrrRo.",
      "..orrrrrrrrrRRo.", "..orrrrrrrrrRRo.", "...orrrrrrrRRo..", "...orrrrrrRRRo..",
      "....orrrooRRo...", ".....ooo..oo....", "................", "................",
    ],
  },
  skull: {
    p: { o: "#4b4b4b", w: "#e8e8e8", s: "#c4c4c4", k: "#1a1a1a" },
    r: [
      "....oooooooo....", "...owwwwwwwwo...", "..owwwwwwwwwwo..", ".owwwwwwwwwwwwo.",
      ".owwwwwwwwwwwso.", ".owkkkwwwwkkkso.", ".owkkkwwwwkkkso.", ".owkkkwwwwkkkso.",
      ".owwwwwkkwwwwso.", "..owwwwkkwwwso..", "...owwwwwwwso...", "...owkwkwkwko...",
      "...owkwkwkwko...", "....oooooooo....", "................", "................",
    ],
  },
  fire: {
    p: { r: "#e8452c", y: "#ffb52e", w: "#fff2a8" },
    r: [
      ".......r........", "......rr........", "......ryr...r...", ".....ryyr..rr...",
      "....ryyyrr.ryr..", "...ryyyyyrryyr..", "...ryywyyyyyyr..", "..ryywwyyyywyyr.",
      "..ryywwwyyywwyr.", "..rywwwwwywwwyr.", "..rywwwwwwwwwyr.", "..ryywwwwwwwyyr.",
      "...ryywwwwwyyr..", "....rryyyyyrr...", "......rrrrr.....", "................",
    ],
  },
  crown: {
    p: { o: "#7a4a00", y: "#ffd23f", Y: "#fff0a0", r: "#ff3b5c", b: "#3db8ff", g: "#42e37b" },
    r: [
      "................", "................", "..o....oo....o..", ".oYo..oYYo..oYo.",
      ".oyyo.oyyo.oyyo.", ".oyyyoyyyyoyyyo.", ".oyyyyyyyyyyyyo.", ".oyyryyybyyygyo.",
      ".oyyyyyyyyyyyyo.", ".oYYYYYYYYYYYYo.", ".oooooooooooooo.", "................",
      "................", "................", "................", "................",
    ],
  },
  slime: {
    p: { o: "#2e7d24", g: "#6fd35a", l: "#b5f59e", k: "#1e5c1a" },
    r: [
      "oooooooooooooooo", "oggggggggggggggo", "ogllgggggggggggo", "oglggggggggggggo",
      "oggggggggggggggo", "oggkkggggggkkggo", "oggkkggggggkkggo", "oggggggggggggggo",
      "oggggggggggggggo", "ogggggggkkgggggo", "oggggggggggggggo", "oggggggggggggggo",
      "oggggggggggggggo", "oggggggggggggggo", "oggggggggggggggo", "oooooooooooooooo",
    ],
  },
  pearl: {
    p: { o: "#0b302c", d: "#145c55", c: "#2aa79b", w: "#8ff5ea" },
    r: [
      "................", "................", ".....oooooo.....", "....oddddddo....",
      "...odddccdddo...", "..oddccccccddo..", "..odccwwccccdo..", "..odcwwcccccdo..",
      "..odccccccccdo..", "..oddccccccddo..", "...odddccdddo...", "....oddddddo....",
      ".....oooooo.....", "................", "................", "................",
    ],
  },
  // ---- server type logos
  paper: {
    p: { o: "#5b6577", w: "#f4f4f4", s: "#c9cfd8", l: "#9aa7b8" },
    r: [
      "..oooooooooo....", "..owwwwwwwwwso..", "..owllllllwwsso.", "..owwwwwwwwwssso",
      "..owllllllllwwwo", "..owwwwwwwwwwwwo", "..owlllllllllwwo", "..owwwwwwwwwwwwo",
      "..owllllllllwwwo", "..owwwwwwwwwwwwo", "..owllllllllllwo", "..owwwwwwwwwwwwo",
      "..owllllllwwwwwo", "..owwwwwwwwwwwwo", "..oooooooooooooo", "................",
    ],
  },
  purpur: { p: { l: "#d6aee6", p: "#b07fc8", d: "#7d4f99" }, r: tile(["llllllld", "lppppppd", "lpppdppd", "lppppppd", "lpdppppd", "lppppppd", "lppppppd", "dddddddd"]) },
  fabric: {
    p: { o: "#6b5636", b: "#e3d2ad", s: "#c9b48a", k: "#7c6440" },
    r: [
      "oooooooooooooooo", "obbbbbbbbbbbbbbo", "obk.k.k.k.k.kkbo", "obsbbbbsbbbbbkbo",
      "obbbbsbbbbsbbbbo", "obkbsbbbbsbbbkbo", "obbbbbbsbbbbbbbo", "obkbbsbbbbbsbkbo",
      "obbsbbbbsbbbbbbo", "obkbbbsbbbbsbkbo", "obbbbbbbbsbbbbbo", "obkbsbbbbbbbbkbo",
      "obbbbbsbbbbsbbbo", "obkk.k.k.k.k.kbo", "obbbbbbbbbbbbbbo", "oooooooooooooooo",
    ],
  },
  forge: {
    p: { o: "#262c36", a: "#7d8ca0", d: "#4a5566", h: "#a9b6c7" },
    r: [
      "................", "................", "oooooooooooooo..", "ohhhaaaaaaaaaao.",
      ".oddddddddddddo.", "..ooooddddoooo..", ".....oddddo.....", ".....oddddo.....",
      ".....oddddo.....", "....oaaaaaao....", "...oaaaaaaaao...", "..oddddddddddo..",
      "..oooooooooooo..", "................", "................", "................",
    ],
  },
  neoforge: {
    p: { o: "#2a1606", f: "#f0913c", w: "#fff3e6", k: "#1b1b1b" },
    r: [
      "................", ".o............o.", ".oo..........oo.", ".ofo........ofo.",
      ".offo......offo.", ".offfoooooofffo.", "offffffffffffffo", "offkkffffffkkffo",
      "offkkffffffkkffo", "owwwffffffffwwwo", ".owwwwffffwwwwo.", "..owwwwkkwwwwo..",
      "...owwwkkwwwo...", "....owwwwwwo....", ".....oooooo.....", "................",
    ],
  },
  folia: {
    p: { g: "#3e9a34", G: "#7fd36b", o: "#25601f" },
    r: [
      "................", "..........gggg..", "........ggGGGgo.", "......ggGGGGGgo.",
      ".....gGGGGGGgGo.", "....gGGGGGGgGGo.", "...gGGGGGGgGGGo.", "...gGGGGGgGGGgo.",
      "..gGGGGGgGGGGo..", "..gGGGGgGGGGo...", "..gGGGgGGGGo....", "..gGGgGGGo......",
      "..ggGGGgo.......", ".o.oooo.........", "o...............", "................",
    ],
  },
  steve: {
    p: { h: "#3b2716", s: "#c4967a", S: "#a87b60", w: "#ffffff", b: "#5a4aa8", n: "#8a5a42", m: "#6b3a2a" },
    r: ["hhhhhhhh", "hhhhhhhh", "hSsssssh", "ssssssss", "swbssbws", "sssnnsss", "ssmmmmss", "ssssssss"],
  },
};
ARTS.vanilla = ARTS.grass;

// small HUD icons (9x9)
const HEART = [".ooo.ooo.", "orrrorrro", "orwrrrrro", "orrrrrrro", ".orrrrro.", "..orrro..", "...oro...", "....o....", "........."];
const FOOD = [".....ooo.", "....ommmo", "...omlmmo", "..ommmmmo", "..ommmmo.", ".owommo..", "owwoo....", "owo......", ".o......."];
function variant(rows, mode, keep) {
  return rows.map(r => r.split("").map((c, x) => {
    if (c === "." || c === "o") return c;
    if (mode === "empty") return "e";
    if (mode === "half" && !keep(x)) return "e";
    return c;
  }).join(""));
}
ARTS.heart_full = { p: { o: "#1a0000", r: "#ff2a2a", w: "#ffb3b3", e: "#3b1414" }, r: HEART };
ARTS.heart_half = { p: ARTS.heart_full.p, r: variant(HEART, "half", x => x < 5) };
ARTS.heart_empty = { p: ARTS.heart_full.p, r: variant(HEART, "empty") };
ARTS.food_full = { p: { o: "#2b1608", m: "#c56b2d", l: "#e8a060", w: "#efe4d2", e: "#3a2a1c" }, r: FOOD };
ARTS.food_half = { p: ARTS.food_full.p, r: variant(FOOD, "half", x => x >= 4) };
ARTS.food_empty = { p: ARTS.food_full.p, r: variant(FOOD, "empty") };

export const ICON_CHOICES = ["grass", "diamond", "sword", "pickaxe", "tnt", "chest", "heart", "cake", "star", "potion", "apple", "skull", "fire", "crown", "slime", "pearl"];
export const COLOR_CHOICES = ["#5ec44a", "#42e3d3", "#4d7dff", "#ab72ff", "#ff7ac6", "#ff5d5d", "#ff9c3b", "#ffcf3a", "#8b5a3c", "#7d8ca0"];

const svgCache = new Map();
export function pixelSvg(name, cls = "") {
  const key = name + "|" + cls;
  if (svgCache.has(key)) return svgCache.get(key);
  const art = ARTS[name] || ARTS.grass;
  const h = art.r.length, w = Math.max(...art.r.map(r => r.length));
  let rects = "";
  art.r.forEach((row, y) => {
    let x = 0;
    while (x < w) {
      const c = row[x] || ".";
      let run = 1;
      while (x + run < w && (row[x + run] || ".") === c) run++;
      if (c !== "." && art.p[c]) rects += `<rect x="${x}" y="${y}" width="${run}" height="1" fill="${art.p[c]}"/>`;
      x += run;
    }
  });
  const svg = `<svg class="${cls}" viewBox="0 0 ${w} ${h}" shape-rendering="crispEdges" xmlns="http://www.w3.org/2000/svg">${rects}</svg>`;
  svgCache.set(key, svg);
  return svg;
}

/** Draws a pixel art onto a 64x64 PNG (the in-game server list icon). */
export function pixelPng(name, bg = null) {
  const art = ARTS[name] || ARTS.grass;
  const c = document.createElement("canvas");
  c.width = 64; c.height = 64;
  const g = c.getContext("2d");
  if (bg) { g.fillStyle = bg; g.fillRect(0, 0, 64, 64); }
  const h = art.r.length, w = Math.max(...art.r.map(r => r.length));
  const s = Math.floor(64 / Math.max(w, h)), ox = Math.floor((64 - w * s) / 2), oy = Math.floor((64 - h * s) / 2);
  art.r.forEach((row, y) => row.split("").forEach((ch, x) => {
    if (ch !== "." && art.p[ch]) { g.fillStyle = art.p[ch]; g.fillRect(ox + x * s, oy + y * s, s, s); }
  }));
  return new Promise(res => c.toBlob(res, "image/png"));
}

/** Resizes any user image to a 64x64 PNG blob. */
export function resizeTo64(file) {
  return new Promise((resolve, reject) => {
    const img = new Image();
    img.onload = () => {
      const c = document.createElement("canvas"); c.width = 64; c.height = 64;
      const g = c.getContext("2d");
      g.imageSmoothingEnabled = img.width > 64;
      const s = Math.max(64 / img.width, 64 / img.height);
      const w = img.width * s, h = img.height * s;
      g.drawImage(img, (64 - w) / 2, (64 - h) / 2, w, h);
      c.toBlob(resolve, "image/png");
      URL.revokeObjectURL(img.src);
    };
    img.onerror = reject;
    img.src = URL.createObjectURL(file);
  });
}

// ---------------------------------------------------------------- line icons
const P = {
  home: '<path d="M3 11l9-7 9 7"/><path d="M5 10v10h14V10"/><path d="M10 20v-6h4v6"/>',
  plus: '<path d="M12 5v14M5 12h14"/>',
  globe: '<circle cx="12" cy="12" r="9"/><path d="M3 12h18M12 3c3 3.5 3 14.5 0 18M12 3c-3 3.5-3 14.5 0 18"/>',
  gear: '<circle cx="12" cy="12" r="3.2"/><path d="M12 2.5v3M12 18.5v3M4.2 6.3l2.1 2.1M17.7 15.6l2.1 2.1M2.5 12h3M18.5 12h3M4.2 17.7l2.1-2.1M17.7 8.4l2.1-2.1"/>',
  play: '<path d="M7 4.5v15l12-7.5z" fill="currentColor"/>',
  stop: '<rect x="6" y="6" width="12" height="12" rx="2" fill="currentColor"/>',
  restart: '<path d="M20 12a8 8 0 1 1-2.4-5.7"/><path d="M20 4v5h-5"/>',
  zap: '<path d="M13 2L4 14h7l-1 8 9-12h-7z"/>',
  folder: '<path d="M3 7a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z"/>',
  terminal: '<rect x="3" y="4" width="18" height="16" rx="2"/><path d="M7 9l3 3-3 3M13 15h4"/>',
  users: '<circle cx="9" cy="8" r="3.5"/><path d="M2.5 20c.5-4 3-6 6.5-6s6 2 6.5 6"/><circle cx="17" cy="9" r="2.6"/><path d="M16 14c3 0 5 1.7 5.5 5"/>',
  sliders: '<path d="M4 6h10M18 6h2M4 12h4M12 12h8M4 18h12M20 18h0"/><circle cx="16" cy="6" r="2"/><circle cx="10" cy="12" r="2"/><circle cx="18" cy="18" r="2"/>',
  book: '<path d="M4 4.5A2.5 2.5 0 0 1 6.5 2H20v17H6.5A2.5 2.5 0 0 0 4 21.5z"/><path d="M4 19.5V4.5M8 7h8M8 11h6"/>',
  box: '<path d="M21 8l-9-5-9 5 9 5 9-5z"/><path d="M3 8v8l9 5 9-5V8M12 13v8"/>',
  file: '<path d="M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8z"/><path d="M14 3v5h5"/>',
  save: '<path d="M5 3h11l4 4v12a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V5a2 2 0 0 1 1-2z"/><path d="M8 3v5h7V3M8 21v-7h8v7"/>',
  link: '<path d="M10 14a4 4 0 0 0 5.7 0l3-3a4 4 0 0 0-5.7-5.7l-1 1"/><path d="M14 10a4 4 0 0 0-5.7 0l-3 3a4 4 0 0 0 5.7 5.7l1-1"/>',
  copy: '<rect x="8" y="8" width="13" height="13" rx="2"/><path d="M16 8V5a2 2 0 0 0-2-2H5a2 2 0 0 0-2 2v9a2 2 0 0 0 2 2h3"/>',
  check: '<path d="M4 12l5 5L20 6"/>',
  x: '<path d="M6 6l12 12M18 6L6 18"/>',
  trash: '<path d="M4 7h16M9 7V4h6v3M6 7l1 13h10l1-13M10 11v6M14 11v6"/>',
  edit: '<path d="M4 20h4L19 9l-4-4L4 16z"/><path d="M13 7l4 4"/>',
  upload: '<path d="M12 16V4M7 9l5-5 5 5M4 17v3h16v-3"/>',
  download: '<path d="M12 4v12M7 11l5 5 5-5M4 17v3h16v-3"/>',
  search: '<circle cx="11" cy="11" r="7"/><path d="M20 20l-4-4"/>',
  refresh: '<path d="M20 11a8 8 0 0 0-14.5-4.5L4 8M4 4v4h4M4 13a8 8 0 0 0 14.5 4.5L20 16M20 20v-4h-4"/>',
  external: '<path d="M14 4h6v6M20 4l-9 9M18 14v5a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V7a1 1 0 0 1 1-1h5"/>',
  info: '<circle cx="12" cy="12" r="9"/><path d="M12 11v6M12 7.5v.5"/>',
  warning: '<path d="M12 3l10 18H2z"/><path d="M12 10v5M12 18v.5"/>',
  left: '<path d="M15 5l-7 7 7 7"/>',
  right: '<path d="M9 5l7 7-7 7"/>',
  down: '<path d="M5 9l7 7 7-7"/>',
  cpu: '<rect x="6" y="6" width="12" height="12" rx="2"/><path d="M9 2v4M15 2v4M9 18v4M15 18v4M2 9h4M2 15h4M18 9h4M18 15h4"/><rect x="9.5" y="9.5" width="5" height="5"/>',
  ram: '<rect x="2" y="7" width="20" height="10" rx="1.5"/><path d="M6 17v3M10 17v3M14 17v3M18 17v3M6 10v4M10 10v4M14 10v4M18 10v4"/>',
  clock: '<circle cx="12" cy="12" r="9"/><path d="M12 7v5l3 3"/>',
  pin: '<path d="M12 21s-7-6.5-7-12a7 7 0 0 1 14 0c0 5.5-7 12-7 12z"/><circle cx="12" cy="9" r="2.5"/>',
  heart: '<path d="M12 20s-8-5-8-11a4.5 4.5 0 0 1 8-2.8A4.5 4.5 0 0 1 20 9c0 6-8 11-8 11z"/>',
  rocket: '<path d="M5 15c-1.5 1-2 4-2 6 2 0 5-.5 6-2M9 11l4 4M14.5 3.5C18 3 21 3 21 3s0 3-.5 6.5c-.6 4-5.5 8.5-8.5 9.5L5 12c1-3 5.5-7.9 9.5-8.5z"/><circle cx="15.5" cy="8.5" r="1.5"/>',
  star: '<path d="M12 3l2.8 5.8 6.2.9-4.5 4.4 1 6.2L12 17.4 6.5 20.3l1-6.2L3 9.7l6.2-.9z"/>',
  eye: '<path d="M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7S2 12 2 12z"/><circle cx="12" cy="12" r="3"/>',
  wifi: '<path d="M2 9a15 15 0 0 1 20 0M5.5 12.5a10 10 0 0 1 13 0M9 16a5 5 0 0 1 6 0"/><circle cx="12" cy="19.5" r="1" fill="currentColor"/>',
  shield: '<path d="M12 3l8 3v6c0 5-3.5 8-8 9-4.5-1-8-4-8-9V6z"/>',
  lock: '<rect x="5" y="11" width="14" height="10" rx="2"/><path d="M8 11V7a4 4 0 0 1 8 0v4"/>',
  crown: '<path d="M3 8l4 4 5-7 5 7 4-4-2 11H5z"/>',
  ban: '<circle cx="12" cy="12" r="9"/><path d="M5.6 5.6l12.8 12.8"/>',
  door: '<path d="M14 4h5v16h-5M10 8l-4 4 4 4M6 12h10"/>',
  message: '<path d="M4 5h16v11H9l-5 4z"/>',
  send: '<path d="M21 3L10 14M21 3l-7 18-4-7-7-4z"/>',
  sun: '<circle cx="12" cy="12" r="4"/><path d="M12 2v2M12 20v2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M2 12h2M20 12h2M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4"/>',
  moon: '<path d="M20 15A8 8 0 1 1 9 4a6.5 6.5 0 0 0 11 11z"/>',
  sound: '<path d="M4 9v6h4l5 4V5L8 9z"/><path d="M16 9a4 4 0 0 1 0 6M18.5 6.5a8 8 0 0 1 0 11"/>',
  mute: '<path d="M4 9v6h4l5 4V5L8 9z"/><path d="M17 9l5 6M22 9l-5 6"/>',
  skull: '<path d="M12 3a8 8 0 0 0-8 8c0 3 1.5 4.8 3 5.8V20h10v-3.2c1.5-1 3-2.8 3-5.8a8 8 0 0 0-8-8z"/><circle cx="9" cy="11.5" r="1.6"/><circle cx="15" cy="11.5" r="1.6"/>',
  map: '<path d="M9 4L3 6v14l6-2 6 2 6-2V4l-6 2z"/><path d="M9 4v14M15 6v14"/>',
  bolt: '<path d="M13 2L4 14h7l-1 8 9-12h-7z"/>',
  gamepad: '<rect x="2" y="7" width="20" height="11" rx="5"/><path d="M7 11v3M5.5 12.5h3"/><circle cx="16" cy="11.5" r="1" fill="currentColor"/><circle cx="18" cy="13.5" r="1" fill="currentColor"/>',
  chart: '<path d="M4 20V10M10 20V4M16 20v-7M22 20H2"/>',
  power: '<path d="M12 3v9"/><path d="M6.3 6.3a8 8 0 1 0 11.4 0"/>',
  dots: '<circle cx="5" cy="12" r="1.5" fill="currentColor"/><circle cx="12" cy="12" r="1.5" fill="currentColor"/><circle cx="19" cy="12" r="1.5" fill="currentColor"/>',
  palette: '<path d="M12 3a9 9 0 1 0 0 18c1.5 0 2-1 2-2 0-1.5-1.5-1.5-1.5-3S14 14 15.5 14H18a3 3 0 0 0 3-3c0-4.5-4-8-9-8z"/><circle cx="7.5" cy="11" r="1.2" fill="currentColor"/><circle cx="10" cy="7" r="1.2" fill="currentColor"/><circle cx="15" cy="7.5" r="1.2" fill="currentColor"/>',
  key: '<circle cx="8" cy="15" r="4"/><path d="M11 12l9-9M16 7l3 3M14 9l2 2"/>',
  tunnel: '<path d="M3 20V11a9 9 0 0 1 18 0v9"/><path d="M7 20v-8a5 5 0 0 1 10 0v8"/>',
  router: '<rect x="3" y="13" width="18" height="7" rx="2"/><path d="M7 16.5h.01M11 16.5h.01M12 13V9M8.5 6.5a5 5 0 0 1 7 0M6 4a8.5 8.5 0 0 1 12 0"/>',
  archive: '<rect x="3" y="4" width="18" height="5" rx="1"/><path d="M5 9v10a1 1 0 0 0 1 1h12a1 1 0 0 0 1-1V9M10 13h4"/>',
  phone: '<rect x="6" y="2" width="12" height="20" rx="2.5"/><path d="M11 18h2"/>',
  monitor: '<rect x="2" y="4" width="20" height="13" rx="2"/><path d="M8 21h8M12 17v4"/>',
  qr: '<rect x="3" y="3" width="7" height="7" rx="1"/><rect x="14" y="3" width="7" height="7" rx="1"/><rect x="3" y="14" width="7" height="7" rx="1"/><path d="M14 14h3v3h-3zM20 14v.01M14 20h.01M17 17h4v4h-4"/>',
  world: '<circle cx="12" cy="12" r="9"/><path d="M4 9h5l2 3-2 3H4M14 3.5l-1 4 3 2 4-1M15 20l1-4 3-1"/>',
};
export function icon(name, cls = "ico") {
  return `<svg class="${cls}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">${P[name] || P.info}</svg>`;
}
