// Run from the repository root through tools/Balance/tracker.sh.
import fs from "node:fs/promises";
import { execFileSync } from "node:child_process";
import assert from "node:assert/strict";
import { FileBlob, SpreadsheetFile, Workbook } from "@oai/artifact-tool";

const dir = "tools/Balance", temp = dir + "/bin/track";
const [output, ...logs] = process.argv.slice(2);
const catalog = JSON.parse(await fs.readFile(temp + "/catalog.json", "utf8"));
const issues = Object.entries(JSON.parse(await fs.readFile(dir + "/changes.json", "utf8"))).reverse();
const runs = JSON.parse(execFileSync("python3", ["-B", dir + "/tracker.py", ...logs], { maxBuffer: 64 << 20 }));
const items = new Map(catalog.map(e => [e.Id, e]));
const pretty = text => text.toLowerCase().replace(/\b\w/g, c => c.toUpperCase()).replace("Cpu", "CPU");
const label = id => pretty(items.get(id)?.Name ?? id.replace("fallback/", ""));
const changes = [], index = [], encounters = [], trials = [];
for (const [issue, rec] of issues) {
    assert.match(issue, /^[1-9]\d*$/);
    const key = "#" + issue;
    index.push([key, new Date(rec.date + "T00:00:00Z"), rec.title, rec.weapons, rec.supports, rec.reason, rec.commit, null]);
    for (const {seeds, sector, results} of [rec.simulation, ...rec.comparisons ?? []].filter(Boolean)) {
        for (const [profile, n, survived, allBosses, seconds, kills, seen, lives, hits, shots, drops, recovered] of results) {
            assert(survived <= n && allBosses <= n && kills <= seen && hits <= shots);
            trials.push([key, seeds, sector, profile, n, survived, null, allBosses, seconds, kills, seen, lives, hits, shots, drops ?? "n.a.", recovered ?? "n.a."]);
        }
    }
    for (const row of rec.encounters ?? []) encounters.push([key, ...row]);
    const touched = new Set();
    for (const [scope, rows] of [["Direct", rec.changes], ["Shared", rec.shared ?? []]]) {
        for (const [ids, before, after] of rows) {
            for (const id of ids) {
                const e = items.get(id);
                assert(e, `Unknown item ${id} on ${key}`);
                if (scope === "Shared" && touched.has(id)) continue; // count an issue only once per item
                assert(!touched.has(id), `Duplicate item ${id} on ${key}`);
                touched.add(id);
                const target = pretty(e.Weapon) || rec.partners?.[id] ||
                    (e.Kind === "Loader" ? "All " + pretty(e.Hulls[0]) + " weapons" :
                     ["Workshop", "Fleet", "Mastery", "Fallback", "Module"].includes(e.Kind) ? "No direct weapon change" : "");
                changes.push([key, id, target, label(id), scope, before, after]);
            }
        }
    }
}
const choiceRows = [], runRows = [];
for (const r of runs) {
    runRows.push([r.id, r.build, pretty(r.ship), ({calm:"Low", standard:"Mid", hard:"High"})[r.risk] ?? pretty(r.risk), r.seed ?? "Unrecorded",
        r.selected == null ? "Unknown" : r.selected ? "Selected" : "Random",
        r.controls, r.auto ? "Auto" : "Manual", r.hands, r.rerolls, r.lives, r.bank, r.outcome,
        r.delivered != null ? "+" + r.delivered + " (" + (r.freight ?? "?") + "/200)" :
            r.hauler.map(k=>label("passive/"+k)).join(", ") || "None", r.context,
        r.boss ?? "No crack", r.pulls ?? "n.a.", r.limit ?? "n.a.", r.cracks, r.kills ?? "n.a.",
        r.elites ?? "n.a.", r.gunHits ?? "n.a.", r.firstEvolution ?? "None",
        r.regen ?? "n.a.", r.stolen ?? "n.a.", r.feat ? pretty(r.feat) : "n.a.",
        !r.feat ? "n.a." : r.completed ? "Complete" :
            r.delivered != null ? (r.delivered > 0 ? "Delivered" : "No delivery") : r.eligible ? "Eligible" : "Missed",
        r.bonus ?? "n.a."]);
    assert.equal((r.actions.Picked ?? 0) + (r.actions.Only ?? 0), r.hands-r.rerolls);
    assert.equal(r.cards,r.choices.reduce((sum,e)=>sum+e.Picked+e.Passed+e.Rerolled+e.Only,0));
    for (const e of r.choices) {
        const rivals = e.Rivals.map(([id, kind, n]) => label(id) + (kind.endsWith("Upgrade") ? " upgrade" : "")
            + (n > 1 ? " (" + n + ")" : "")).join(", ");
        choiceRows.push([r.id, e.Stage, e.Item, label(e.Item), null, e.Picked, e.Passed, e.Rerolled, e.Only, null,
            e.FirstMinute, e.LostToUpgrade, rivals, e.Context]);
    }
}

const wb = Workbook.create({ defaultFont: "Helvetica Neue" });
const font = { name: "Helvetica Neue", size: 10, color: "#19374C" };
const letter = n => (n > 26 ? letter(Math.floor((n - 1) / 26)) : "") + String.fromCharCode(65 + (n - 1) % 26);
const sheets = new Map();
function records(name, headers, widths, values, wrap, right) {
    const s = wb.worksheets.add(name);
    const end = values.length + 1, cols = headers.length;
    const area = s.getRangeByIndexes(0, 0, end, cols);
    area.values = [headers, ...values];
    const table = s.tables.add(area, true, name + "Table");
    table.style = "TableStyleLight1";
    table.showFilterButton = true;
    table.showBandedRows = false;
    s.freezePanes.freezeRows(1);
    s.freezePanes.freezeColumns(1);
    area.format.font = font;
    area.format.verticalAlignment = "center";
    area.format.rowHeight = 20;
    const hdr = s.getRangeByIndexes(0, 0, 1, cols);
    hdr.format.fill = "#D9ECF1";
    hdr.format.font = { ...font, bold: true, color: "#14344C" };
    hdr.format.horizontalAlignment = "center";
    hdr.format.wrapText = true;
    hdr.format.rowHeight = 32;
    widths.forEach((w, c) => {
        s.getCell(0,c).format.columnWidthPx = w;
        const range = s.getRangeByIndexes(1,c,values.length,1);
        if (wrap.includes(c)) range.format.wrapText = true;
        range.format.horizontalAlignment = right.includes(c) ? "right" : "left";
        if (right.includes(c)) range.setNumberFormat("#,##0");
    });
    values.forEach((row,i) => {
        let lines = 1;
        for (const c of wrap) {
            let count = 1, chars = 0;
            for (const word of String(row[c]).split(" ")) {
                if (chars + word.length > (widths[c]-14) / 7.25) { count++; chars = 0; }
                chars += word.length + 1;
            }
            lines = Math.max(lines, count);
        }
        const range = s.getRangeByIndexes(i+1, 0, 1, cols);
        if (i%2 === 1) range.format.fill = "#F2F7FA";
        if (lines > 1) range.format.rowHeight = lines * 14 + 6;
    });
    sheets.set(name, {s, end, cols, headers, values});
    return s;
}
const order = ["Support", "Mod", "Weapon", "Path", "Evolution", "Loader", "Workshop", "Fleet", "Mastery", "Fallback", "Module"];
catalog.sort((a,b) => order.indexOf(a.Kind) - order.indexOf(b.Kind) || a.Weapon.localeCompare(b.Weapon)
    || a.Name.localeCompare(b.Name));
const cover = records("Coverage", ["Item ID","Type","Item","Weapon","Direct issues","Shared only","Tuning","Available on"],
    [168,102,178,166,102,101,132,311], catalog.map(e => [e.Id,e.Kind,label(e.Id),pretty(e.Weapon),null,null,null,
        e.Hulls.length === 7 ? "All seven hulls" : e.Hulls.map(pretty).join(", ")]), [0,2,7], [4,5]);
const issueSheet = records("Issues", ["GitHub issue","Date","Title","Weapons affected","Supports affected","Why it changed","Commits","GitHub"],
    [106,114,214,285,263,254,143,117], index, [2,3,4,5,6], [1]);
issueSheet.getRange(`B2:B${index.length + 1}`).setNumberFormat("dd mmm yyyy");
const changeSheet = records("Changes", ["GitHub issue","Item ID","Weapons affected","Item","Scope","Before","After"],
    [105,169,220,172,99,255,365], changes, [1,2,3,5,6], []);
if (encounters.length) records("Encounters", ["GitHub issue","System","Before","After"],
    [115,195,292,507], encounters, [1,2,3], []);
const parts = catalog.filter(e => e.Module).map(e => {
    const m = e.Module;
    const key = changes.filter(r => r[1] === e.Id).map(r => r[0]).join(", ");
    return [key, e.Name, m.Rarity, m.ForHold ? "The Hold" : "Ship", m.Slots, m.Unique ? "Unique" : "Stacks",
        m.Source, m.Price ?? "Boss only", m.Benefit];
});
if (parts.length) records("Modules", ["GitHub issue","Module","Rarity","Fits","Slots","Stacking","Source","Price in Iron","Effect"],
    [108,155,117,108,72,104,140,112,284], parts, [0,8], [4,7]);
const ranges = (s, col, f) => {
    const {end} = sheets.get(s.name);
    s.getRange(`${col}2:${col}${end}`).formulas = Array.from({length:end-1}, (_,i)=>[f(i+2)]);
};
if (trials.length) {
    const sim = records("Simulation", ["GitHub issue","Seeds","Risk","Workshop and rules","Runs","Survived","Survival","All bosses cracked","Mean time (s)","Elite kills","Elites seen","Hulls lost","Gun hits","Shots fired by enemies","Modules dropped","Modules recovered"],
        [108,124,79,208,78,91,97,116,110,90,89,92,88,122,104,104], trials, [3], [4,5,6,7,8,9,10,11,12,13,14,15]);
    ranges(sim,"G", i => `=IF(E${i}=0,"n.a.",F${i}/E${i})`);
    sim.getRange(`G2:G${trials.length+1}`).setNumberFormat("0.0%");
    sim.getRange(`I2:I${trials.length+1}`).setNumberFormat("0.0");
}
const tint = (s, col, value, bg, color) => {
    s.getRange(`${col}2:${col}${sheets.get(s.name).end}`).conditionalFormats.addCustom(
        `=${col}2="${value}"`, {fill:bg, font:{color,bold:true}});
};
ranges(issueSheet, "H", i => `=HYPERLINK("https://github.com/DrakosGate/PocketSpace/issues/"&RIGHT(A${i},LEN(A${i})-1),"Open issue")`);
issueSheet.getRange(`H2:H${index.length+1}`).format.font = {...font, underline:"single", color:"#006795"};
const changesEnd = changes.length+1;
changeSheet.getRange(`E2:E${changesEnd}`).dataValidation = {rule: {type:"list", values:["Direct","Shared"]}};
for(const [col, scope] of [["E","Direct"],["F","Shared"]]) {
    ranges(cover, col, i => `=COUNTIFS(Changes!$A$2:$A$${changesEnd},"<>",Changes!$B$2:$B$${changesEnd},$A${i},Changes!$E$2:$E$${changesEnd},"${scope}")`);
}
ranges(cover,"G",i=>`=IF(E${i}>0,"Direct",IF(F${i}>0,"Shared only","Untouched"))`);
tint(cover,"G","Untouched","#FCE7CE","#8B430A");
tint(cover,"G","Shared only","#E4EDF9","#2D557A");
tint(cover,"G","Direct","#D6F3E9","#125B51");
if (runs.length) {
    const ores = JSON.parse(await fs.readFile("data/resources.json","utf8")).resources;
    const oreMix = a => a.map((n, i) => n ? n + " " + pretty(ores[i].name) : "").filter(Boolean).join(", ") || "None";
    const trades = runs.map(r => {
        const stage = !r.market ? "Unrecorded" : !r.visitor ? "No visit" : r.bought ? "Bought" :
            r.opened ? "Passed" : "Unseen";
        const gear = Object.entries(r.fitted).map(([k,n]) => label(k) + " x" + n).join(", ");
        const drops = r.drops.map(id => label("module/" + id)).join(", ");
        const known = v => r.market ? v : "n.a.";
        return [r.id, pretty(r.ship), known(r.visitor || "None"), stage, known(r.offered ? label("module/" + r.offered) : "None"),
            known(oreMix(r.paid)), known(oreMix(r.received)), known(gear || "None"), known(r.hunters),
            known(drops || "None"), known(!drops ? "None" : r.outcome === "Died" ? "Lost" : "Recovered")];
    });
    records("Traders", ["Run","Ship","Trader","Offer status","Module offered","Ore paid","Ore received","Fitted on launch","Beacon Elites","Boss drops","Salvage"],
        [64,100,114,130,156,198,198,211,103,193,103], trades, [4,5,6,7,9], [8]);
    const oreRows = runs.flatMap(r => r.stow.map((amount, i) => [
        r.id, r.build, pretty(r.ship), pretty(ores[i].name), amount,
        r.bonuses[i] ?? "n.a.", r.chestAmount == null ? "n.a." : r.chest === i ? r.chestAmount : 0,
        r.banked[i], r.outcome
    ]));
    if (oreRows.length) records("Ore", ["Run","App build","Ship","Ore","Stow","Bonus","Of which chest","Banked","Outcome"],
        [76,155,120,110,94,94,135,100,147], oreRows, [], [4,5,6,7]);
    const rounds = records("Rounds", ["Run","App build","Ship","Risk","Seed","Seed choice","Steering","Fire","Hands","Rerolls","Lives lost","Banked ore","Outcome","Hauler progress","Guidance","First boss crack (s)","Gravity bursts",
        "Limit (s)","Bosses cracked","Elite kills","Elites seen","Gun hits","First evolution (s)",
        "Hull regenerated","Life stolen","Feat ship","Feat result","Bonus rate"],
        [75,150,100,95,120,116,128,95,82,82,90,106,129,172,135,105,106,98,98,98,98,90,119,112,99,118,113,105], runRows, [13], [8,9,10,11,15,16,17,18,19,20,21,22,23,24,27]);
    rounds.getRange(`X2:Y${runRows.length+1}`).setNumberFormat("0.0");
    rounds.getRange(`AB2:AB${runRows.length+1}`).setNumberFormat("0%");
    rounds.getRange(`W2:W${runRows.length+1}`).setNumberFormat("0.0");
    rounds.getRange(`P2:P${runRows.length+1}`).setNumberFormat("0.0");
}
if(choiceRows.length) {
    const s = records("Choices", ["Run","Stage","Item ID","Card","Shown","Picked","Passed","Rerolled","Only card","Pick rate","Decided in first minute","Lost to upgrade","Chosen instead","Guidance"],
        [70,105,157,169,87,83,86,92,90,99,121,119,392,122], choiceRows, [12], [4,5,6,7,8,9,10,11]);
    tint(s,"N","Suggested","#E4EDF9","#2D557A");
    ranges(s,"E",i=>`=SUM(F${i}:I${i})`);
    ranges(s,"J",i=>`=IF(SUM(F${i}:G${i})=0,"n.a.",F${i}/SUM(F${i}:G${i}))`);
    s.getRange(`J2:J${choiceRows.length+1}`).setNumberFormat("0.0%");
    s.getRange(`D2:D${choiceRows.length+1}`).conditionalFormats.addCustom(
        '=AND(F2=0,G2>0)', {fill:"#FCE7CE",font:{color:"#8B430A"}});
    s.getRange(`F2:F${choiceRows.length+1}`).conditionalFormats.addCustom(
        '=F2>0',{fill:"#D6F3E9",font:{color:"#125B51",bold:true}});

    // Separate guided runs and builds. Upgrade decisions never count as first use.
    const offered = new Set(choiceRows.filter(r => r[1] !== "Upgrade" && r[1] !== "Fallback").map(r => r[2]));
    if (offered.size) {
        const recent = runs.slice(-8);
        const x = records("Exploration", ["Item ID","Card","Type",...recent.map(r=>r.id)],
            [176,194,130,...recent.map(()=>137)],
            catalog.filter(e=>offered.has(e.Id)).map(e=>[e.Id,label(e.Id),e.Kind,...recent.map(()=>null)]), [], []);
        const end = choiceRows.length+1;
        recent.forEach((run,n) => {
            const col = letter(n+4);
            const total = (src,i) => `SUMIFS(Choices!$${src}$2:$${src}$${end},Choices!$A$2:$A$${end},${col}$1,Choices!$C$2:$C$${end},$A${i},Choices!$B$2:$B$${end},"<>Upgrade")`;
            ranges(x,col,i=>`=IF(${total("F",i)}>0,"Picked",IF(${total("G",i)}>0,"Passed",IF(${total("I",i)}>0,"Only card",IF(${total("H",i)}>0,"Rerolled","No offer"))))`);
            tint(x,col,"Picked","#D6F3E9","#125B51");
            tint(x,col,"Passed","#FCE7CE","#8B430A");
            tint(x,col,"No offer","#F2F4F8","#68798B");
        });
    }
}
wb.recalculate();
const result = await SpreadsheetFile.exportXlsx(wb);
await result.save(output);
const reopened = await SpreadsheetFile.importXlsx(await FileBlob.load(output));
for(const [name, {s, end, cols, headers}] of sheets){
    const sheet = reopened.worksheets.getItem(name);
    assert.deepEqual(sheet.getRangeByIndexes(0,0,1,cols).values[0],headers);
    assert(sheet.tables.items.length===1);
    const preview = await wb.render({sheetName:name,range:`A1:${letter(cols)}${name === "Encounters" ? end : Math.min(end,11)}`,scale:1,format:"png"});
    await fs.writeFile(`${temp}/${name}.png`,new Uint8Array(await preview.arrayBuffer()));
    console.log(name, end-1);
}
if (trials.length) {
    const sim = reopened.worksheets.getItem("Simulation");
    for (const [i, row] of trials.entries()) {
        assert.equal(sim.getCell(i+1, 6).values[0][0], row[4] ? row[5] / row[4] : "n.a.");
    }
}
const C = reopened.worksheets.getItem("Coverage");
const I = reopened.worksheets.getItem("Issues");
const S = reopened.worksheets.getItem("Changes");
const count = {};
for(const [i, row] of C.getRange(`A2:G${catalog.length+1}`).values.entries()){
    const e = catalog[i];
    const hits = changes.filter(r => r[1] === e.Id);
    assert.equal(row[0], e.Id);
    assert.equal(row[4], hits.filter(h=>h[4]==="Direct").length);
    assert.equal(row[5], hits.filter(h=>h[4]==="Shared").length);
    assert.equal(row[6], row[4] ? "Direct" : row[5] ? "Shared only" : "Untouched");
    count[row[6]] = (count[row[6]] ?? 0)+1;
}
console.log("Coverage",count, "Issue links", I.getRange(`H2:H${index.length+1}`).values);
if (choiceRows.length) {
    const Q = reopened.worksheets.getItem("Choices");
    for (const [i,row] of Q.getRange(`A2:N${choiceRows.length+1}`).values.entries()) {
        const [, , id,, ,picked,passed,rerolled,only] = choiceRows[i];
        assert.equal(row[2],id);
        assert.equal(row[13],choiceRows[i][13]);
        assert.equal(row[4],picked+passed+rerolled+only);
        if (picked+passed) assert(Math.abs(row[9] - picked/(picked+passed)) < 0.000001);
        else assert.equal(row[9],"n.a.");
    }
    const rows = sheets.has("Exploration") ? reopened.worksheets.getItem("Exploration").getUsedRange().values.slice(1) : [];
    for (const [id,,, ...actual] of rows) {
        assert.deepEqual(actual,runs.slice(-8).map(r=>{
            const entries = r.choices.filter(c=>c.Item===id && c.Stage!=="Upgrade");
            const action = ["Picked","Passed","Only","Rerolled"].find(a=>entries.some(c=>c[a]>0));
            return action === "Only" ? "Only card" : action ?? "No offer";
        }));
    }
    Q.getRange("F2:I2").values = [[0,0,2,0]];
    reopened.recalculate();
    assert.equal(Q.getRange("J2").values[0][0],"n.a.");
    Q.getRange("F2").values = [[1]];
    reopened.recalculate();
    assert.equal(Q.getRange("J2").values[0][0],1);
}
const testRow = catalog.findIndex(e=>e.Id===changes[0][1])+2;
const cell = C.getRange("E"+testRow);
const before = cell.values[0][0];
S.getRange("A2").clear({applyTo:"contents"});
reopened.recalculate();
assert.equal(cell.values[0][0],before-1);
S.getRange("A2").values = [[changes[0][0]]];
reopened.recalculate();
assert.equal(cell.values[0][0],before);
console.log("Saved tables, source counts and recalculation verified.");
