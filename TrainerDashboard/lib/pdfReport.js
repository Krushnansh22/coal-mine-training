'use strict';

const PDFDocument = require('pdfkit');

/* ------------------------------------------------------------------ */
/*  Industrial palette (matches the React dashboard)                   */
/* ------------------------------------------------------------------ */
const C = {
  obsidian: '#0B111A',
  panel: '#121622',
  panelAlt: '#181D2A',
  panelTint: '#F3F4F6',
  border: '#D6DBE3',
  grid: '#E5E7EB',
  text: '#111827',
  muted: '#4B5563',
  onDark: '#E5E7EB',
  onDarkMuted: '#9CA3AF',
  amber: '#B45309',
  amberSoft: '#FFD966',
  green: '#4ADE80',
  greenDark: '#15803D',
  red: '#F87171',
  redDark: '#B91C1C',
  cyan: '#38BDF8',
  cyanDark: '#0369A1',
  white: '#FFFFFF',
  black: '#000000'
};

const PAGE_MARGIN = 40;
const CONTENT_WIDTH = 515; // A4 width (595) minus both margins
const HEADER_HEIGHT = 112;

/* ------------------------------------------------------------------ */
/*  Small helpers                                                      */
/* ------------------------------------------------------------------ */
function clean(value, max = 4000) {
  if (value === undefined || value === null) return '';
  return String(value)
    .replace(/[\u2013\u2014]/g, '-')
    .replace(/[\u2018\u2019]/g, "'")
    .replace(/[\u201C\u201D]/g, '"')
    .replace(/[^\x20-\x7E\n]/g, ' ')
    .replace(/[ \t]+/g, ' ')
    .slice(0, max)
    .trim();
}

function num(value, fallback = 0) {
  const n = Number(value);
  return Number.isFinite(n) ? n : fallback;
}

function fmtDate(value) {
  if (!value) return 'N/A';
  const d = new Date(value);
  if (Number.isNaN(d.getTime())) return clean(value);
  return d.toLocaleString('en-GB', {
    day: '2-digit',
    month: 'short',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
    second: '2-digit',
    hour12: false
  });
}

function fmtDuration(seconds) {
  const s = Math.max(0, Math.round(num(seconds)));
  const mins = Math.floor(s / 60);
  const secs = s % 60;
  return `${String(mins).padStart(2, '0')}:${String(secs).padStart(2, '0')}`;
}

function ensureSpace(doc, needed) {
  const bottomLimit = doc.page.height - 70;
  if (doc.y + needed > bottomLimit) doc.addPage();
}

function sectionTitle(doc, label) {
  ensureSpace(doc, 34);
  doc
    .fillColor(C.amber)
    .font('Helvetica-Bold')
    .fontSize(10)
    .text(clean(label).toUpperCase(), PAGE_MARGIN, doc.y + 8, {
      width: CONTENT_WIDTH,
      characterSpacing: 1.2
    });
  const y = doc.y + 2;
  doc.strokeColor(C.border).lineWidth(0.8).moveTo(PAGE_MARGIN, y).lineTo(PAGE_MARGIN + CONTENT_WIDTH, y).stroke();
  doc.y = y + 8;
}

function labelValue(doc, label, value, x, y, width) {
  doc.fillColor(C.muted).font('Helvetica-Bold').fontSize(8).text(clean(label).toUpperCase(), x, y, {
    width,
    lineBreak: false
  });
  doc.fillColor(C.text).font('Helvetica').fontSize(9.5).text(clean(value) || 'N/A', x, y + 11, {
    width,
    lineBreak: false
  });
}

/* ------------------------------------------------------------------ */
/*  Report builder                                                     */
/* ------------------------------------------------------------------ */
function buildSessionReport(rawSession, stream) {
  const session = rawSession || {};
  const sessionId = clean(session.sessionId || session._id || 'UNKNOWN');
  const doc = new PDFDocument({
    size: 'A4',
    margin: PAGE_MARGIN,
    bufferPages: true,
    info: {
      Title: `CoalMineVR Session Report - ${sessionId}`,
      Author: 'CoalMineVR Trainer Dashboard',
      Subject: 'DGMS safety training assessment report',
      Keywords: 'coal mine, safety training, DGMS, VR, AR, assessment'
    }
  });

  doc.pipe(stream);

  if (session.trainingSession) {
    writeTrainingSummary(doc, session, sessionId);
    for (const attempt of session.attempts || []) {
      doc.addPage();
      writeAttempt(doc, attempt);
    }
  } else {
    writeAttempt(doc, session);
  }

  /* ---------------- Footer + page numbers ---------------- */
  const range = doc.bufferedPageRange();
  for (let i = range.start; i < range.start + range.count; i += 1) {
    doc.switchToPage(i);
    const footerY = doc.page.height - 62;
    doc.strokeColor(C.border).lineWidth(0.6).moveTo(PAGE_MARGIN, footerY).lineTo(PAGE_MARGIN + CONTENT_WIDTH, footerY).stroke();
    doc.fillColor(C.muted).font('Helvetica').fontSize(7).text(
      'CoalMineVR  |  DGMS-aligned training practice record  |  This report is generated from session telemetry and is not a legal certificate.',
      PAGE_MARGIN,
      footerY + 6,
      { width: CONTENT_WIDTH - 80, lineBreak: false }
    );
    doc.fillColor(C.muted).font('Courier').fontSize(7).text(`Page ${i + 1} / ${range.count}`, PAGE_MARGIN + CONTENT_WIDTH - 70, footerY + 6, {
      width: 70,
      align: 'right',
      lineBreak: false
    });
  }

  doc.end();
  return doc;
}

function writeTrainingSummary(doc, session, sessionId) {
  const attempts = session.attempts || [];
  const completed = attempts.filter(attempt => attempt.status === 'completed');
  doc.fillColor(C.obsidian).font('Helvetica-Bold').fontSize(22).text('Training session report');
  doc.moveDown(0.6).font('Helvetica').fontSize(11);
  doc.text(`Session ID: ${sessionId}`);
  doc.text(`Employee ID: ${clean(session.traineeId) || 'Unknown'}`);
  doc.text(`Started: ${fmtDate(session.startedAt)}`);
  doc.text(`Ended: ${session.completedAt ? fmtDate(session.completedAt) : 'In progress'}`);
  doc.text(`Duration: ${fmtDuration(session.durationSeconds)}`);
  doc.text(`Runs: ${attempts.length} recorded, ${completed.length} completed`);
  doc.text(`Score across completed runs: ${num(session.score)} / ${num(session.totalAnswered)}`);
  doc.moveDown();
  sectionTitle(doc, 'Scenario attempts');
  if (!attempts.length) doc.text('No attempts recorded.');
  attempts.forEach((attempt, index) => {
    ensureSpace(doc, 50);
    const outcome = attempt.status === 'completed' ? (attempt.passed ? 'PASS' : 'FAIL') : clean(attempt.status).replace('_', ' ');
    doc.fillColor(C.obsidian).font('Helvetica-Bold').fontSize(10)
      .text(`${index + 1}. ${clean(attempt.scenarioTitle || attempt.scenario, 100)} (${clean(attempt.mode)})`);
    doc.font('Helvetica').text(`${outcome}  |  ${num(attempt.score)} / ${num(attempt.totalAnswered)}  |  ${fmtDuration(attempt.durationSeconds)}`);
    doc.moveDown(0.5);
  });
}

function writeAttempt(doc, session) {
  const sessionId = clean(session.sessionId || session._id || 'UNKNOWN');
  const percentage = Math.max(0, Math.min(100, num(session.percentage, 0)));
  const passMark = num(session.passMark, 0.7);
  const passed = typeof session.passed === 'boolean' ? session.passed : percentage >= passMark * 100;
  const status = clean(session.status || 'completed').toUpperCase();
  const outcome = status === 'COMPLETED' ? (passed ? 'PASS' : 'FAIL') : status.replace('_', ' ');
  const accent = status !== 'COMPLETED' ? C.amber : passed ? C.green : C.red;

  /* ---------------- Header band ---------------- */
  doc.rect(0, 0, doc.page.width, HEADER_HEIGHT).fill(C.obsidian);
  doc.rect(0, HEADER_HEIGHT - 4, doc.page.width, 4).fill(C.amber);

  doc.fillColor(C.amberSoft).font('Helvetica-Bold').fontSize(24).text('CoalMineVR', PAGE_MARGIN, 30, {
    lineBreak: false
  });
  doc.fillColor(C.onDark).font('Helvetica-Bold').fontSize(11).text('DGMS TRAINING ASSESSMENT REPORT', PAGE_MARGIN, 62, {
    width: CONTENT_WIDTH,
    lineBreak: false
  });
  doc.fillColor(C.onDarkMuted).font('Helvetica').fontSize(8).text(
    'VR/AR-Based Safety Training and Skill Assessment System  |  Report generated from recorded telemetry',
    PAGE_MARGIN,
    79,
    { width: CONTENT_WIDTH, lineBreak: false }
  );

  doc.y = HEADER_HEIGHT + 20;

  /* ---------------- Session identity ---------------- */
  const idY = doc.y;
  doc.roundedRect(PAGE_MARGIN, idY, CONTENT_WIDTH, 58, 5).fillAndStroke(C.panel, C.border);
  doc.fillColor(C.onDarkMuted).font('Helvetica-Bold').fontSize(7.5).text('SESSION IDENTIFIER', PAGE_MARGIN + 14, idY + 9, {
    lineBreak: false
  });
  doc.fillColor(C.white).font('Courier-Bold').fontSize(16).text(sessionId, PAGE_MARGIN + 14, idY + 23, {
    width: CONTENT_WIDTH - 150,
    lineBreak: false
  });

  const badgeW = 112;
  const badgeX = PAGE_MARGIN + CONTENT_WIDTH - badgeW - 14;
  doc.roundedRect(badgeX, idY + 13, badgeW, 32, 4).fill(accent);
  doc.fillColor(C.obsidian).font('Helvetica-Bold').fontSize(12).text(outcome, badgeX, idY + 23, {
    width: badgeW,
    align: 'center',
    lineBreak: false
  });
  doc.y = idY + 74;

  /* ---------------- Trainee / scenario metadata ---------------- */
  sectionTitle(doc, 'Trainee & Deployment');
  const metaY = doc.y;
  labelValue(doc, 'Trainee ID', session.traineeId, PAGE_MARGIN, metaY, 150);
  labelValue(doc, 'Mode', session.mode, PAGE_MARGIN + 170, metaY, 100);
  labelValue(doc, 'Scenario', session.scenarioTitle || session.scenario, PAGE_MARGIN + 290, metaY, 225);

  labelValue(doc, 'Device', session.deviceModel, PAGE_MARGIN, metaY + 34, 210);
  labelValue(doc, 'App Version', session.appVersion, PAGE_MARGIN + 230, metaY + 34, 90);
  labelValue(doc, 'Control Mode', session.controlMode, PAGE_MARGIN + 340, metaY + 34, 175);
  doc.y = metaY + 74;

  sectionTitle(doc, 'Timing');
  const timeY = doc.y;
  labelValue(doc, 'Started', fmtDate(session.startedAt || session.timestamp), PAGE_MARGIN, timeY, 200);
  labelValue(doc, 'Completed', fmtDate(session.completedAt), PAGE_MARGIN + 220, timeY, 200);
  labelValue(doc, 'Duration', fmtDuration(session.durationSeconds), PAGE_MARGIN + 440, timeY, 75);
  doc.y = timeY + 34;

  /* ---------------- Result summary ---------------- */
  sectionTitle(doc, 'Result Summary');
  const resultY = doc.y;
  doc.roundedRect(PAGE_MARGIN, resultY, CONTENT_WIDTH, 76, 5).fillAndStroke(C.panelAlt, accent);

  const cells = [
    { label: 'SCORE', value: `${num(session.score)} / ${num(session.totalAnswered)}` },
    { label: 'PERCENTAGE', value: `${Math.round(percentage)}%`, color: accent },
    { label: 'PASS MARK', value: `${Math.round(passMark * 100)}%` },
    { label: 'STATUS', value: status, color: accent }
  ];
  const cellW = CONTENT_WIDTH / cells.length;
  cells.forEach((cell, i) => {
    const x = PAGE_MARGIN + i * cellW + 12;
    doc.fillColor(C.onDarkMuted).font('Helvetica-Bold').fontSize(7.5).text(cell.label, x, resultY + 14, {
      width: cellW - 20,
      lineBreak: false
    });
    doc.fillColor(cell.color || C.onDark).font('Helvetica-Bold').fontSize(15).text(cell.value, x, resultY + 31, {
      width: cellW - 20,
      lineBreak: false
    });
  });
  doc.y = resultY + 94;

  if (session.outcomeSummary) {
    doc.fillColor(C.muted).font('Helvetica').fontSize(9).text(clean(session.outcomeSummary), PAGE_MARGIN, doc.y, {
      width: CONTENT_WIDTH,
      lineGap: 2
    });
    doc.y += 8;
  }

  /* ---------------- Competencies ---------------- */
  const competencies = Array.isArray(session.competencies) ? session.competencies : [];
  if (competencies.length > 0) {
    sectionTitle(doc, 'Competency Breakdown');

    const cols = [
      { x: PAGE_MARGIN, w: 35 },
      { x: PAGE_MARGIN + 35, w: 165 },
      { x: PAGE_MARGIN + 200, w: 55 },
      { x: PAGE_MARGIN + 255, w: 50 },
      { x: PAGE_MARGIN + 305, w: 210 }
    ];

    ensureSpace(doc, 24);
    const headY = doc.y;
    doc.rect(PAGE_MARGIN, headY, CONTENT_WIDTH, 20).fill(C.panel);
    ['CODE', 'COMPETENCY', 'RESULT', 'POINTS', 'ASSESSOR NOTE'].forEach((label, i) => {
      doc.fillColor(C.onDarkMuted).font('Helvetica-Bold').fontSize(7.5).text(label, cols[i].x + 4, headY + 6, {
        width: cols[i].w - 8,
        lineBreak: false
      });
    });
    doc.y = headY + 20;

    competencies.forEach((comp, index) => {
      const title = clean(comp.title || comp.code || 'Competency');
      const note = clean(comp.note) || '-';
      const resultText = comp.correct ? 'PASS' : 'FAIL';
      const pointsText = `${num(comp.points)} / ${num(comp.maxPoints)}`;

      doc.font('Helvetica').fontSize(8.5);
      const titleH = doc.heightOfString(title, { width: cols[1].w - 8 });
      const noteH = doc.heightOfString(note, { width: cols[4].w - 8 });
      const rowH = Math.max(24, Math.max(titleH, noteH) + 10);

      ensureSpace(doc, rowH + 2);
      const y = doc.y;
      if (index % 2 === 1) doc.rect(PAGE_MARGIN, y, CONTENT_WIDTH, rowH).fill(C.panelTint);
      doc
        .strokeColor(C.grid)
        .lineWidth(0.5)
        .moveTo(PAGE_MARGIN, y + rowH)
        .lineTo(PAGE_MARGIN + CONTENT_WIDTH, y + rowH)
        .stroke();

      const color = comp.correct ? C.greenDark : C.redDark;
      doc.fillColor(C.muted).font('Courier').fontSize(8).text(clean(comp.code) || '-', cols[0].x + 4, y + 6, {
        width: cols[0].w - 8,
        lineBreak: false
      });
      doc.fillColor(C.text).font('Helvetica-Bold').fontSize(8.5).text(title, cols[1].x + 4, y + 6, {
        width: cols[1].w - 8
      });
      doc.fillColor(color).font('Helvetica-Bold').fontSize(8).text(resultText, cols[2].x + 4, y + 6, {
        width: cols[2].w - 8,
        lineBreak: false
      });
      doc.fillColor(C.text).font('Helvetica').fontSize(8).text(pointsText, cols[3].x + 4, y + 6, {
        width: cols[3].w - 8,
        lineBreak: false
      });
      doc.fillColor(C.muted).font('Helvetica').fontSize(8).text(note, cols[4].x + 4, y + 6, {
        width: cols[4].w - 8
      });

      doc.y = y + rowH;
    });
    doc.y += 8;
  }

  /* ---------------- Event timeline ---------------- */
  const events = Array.isArray(session.events) ? session.events.slice().sort((a, b) => num(a.elapsedSeconds) - num(b.elapsedSeconds)) : [];
  if (events.length > 0) {
    sectionTitle(doc, `Event Timeline (${events.length} logged events)`);
    const shown = events.slice(0, 300);
    shown.forEach((evt, index) => {
      const title = clean(evt.title) || clean(evt.type) || 'Event';
      const detail = clean(evt.detail);
      const severity = clean(evt.severity || 'info').toLowerCase();
      const color =
        severity === 'critical' ? C.redDark : severity === 'warning' ? C.amber : severity === 'success' ? C.greenDark : C.cyanDark;
      const time = `+${fmtDuration(evt.elapsedSeconds)}`;

      doc.font('Helvetica').fontSize(8.5);
      const detailH = detail ? doc.heightOfString(detail, { width: CONTENT_WIDTH - 88 }) : 0;
      const blockH = Math.max(20, 12 + detailH + (detail ? 4 : 0));
      ensureSpace(doc, blockH + 6);

      const y = doc.y;
      doc.fillColor(C.muted).font('Courier').fontSize(7.5).text(time, PAGE_MARGIN, y + 2, {
        width: 46,
        lineBreak: false
      });
      doc.rect(PAGE_MARGIN + 52, y + 3, 3, blockH - 6).fill(color);
      doc.fillColor(C.text).font('Helvetica-Bold').fontSize(8.5).text(title, PAGE_MARGIN + 62, y + 1, {
        width: CONTENT_WIDTH - 62
      });
      if (detail) {
        doc.fillColor(C.muted).font('Helvetica').fontSize(8).text(detail, PAGE_MARGIN + 62, doc.y + 1, {
          width: CONTENT_WIDTH - 62
        });
      }
      doc.y = y + blockH + 2;

      if (index < shown.length - 1) {
        doc
          .strokeColor(C.grid)
          .lineWidth(0.4)
          .moveTo(PAGE_MARGIN + 52, doc.y)
          .lineTo(PAGE_MARGIN + CONTENT_WIDTH, doc.y)
          .stroke();
        doc.y += 3;
      }
    });

    if (events.length > shown.length) {
      ensureSpace(doc, 18);
      doc.fillColor(C.muted).font('Helvetica-Oblique').fontSize(8).text(
        `Timeline truncated to the first ${shown.length} events. Full telemetry is available in the dashboard.`,
        PAGE_MARGIN,
        doc.y,
        { width: CONTENT_WIDTH }
      );
    }
  }

}

module.exports = { buildSessionReport };
