require('dotenv').config();
const express = require('express');
const mongoose = require('mongoose');
const cors = require('cors');
const fs = require('fs');
const path = require('path');
const { PassThrough } = require('stream');
const { buildSessionReport } = require('./lib/pdfReport');

const app = express();
const PORT = process.env.PORT || 3000;
const MONGODB_URI = process.env.MONGODB_URI || 'mongodb://127.0.0.1:27017/coalminevr';

// ==========================================
// Database connection (serverless-safe)
// ==========================================
// Vercel reuses a warm function instance, so the connection promise is cached
// instead of calling mongoose.connect() on every request. A failed attempt is
// cleared so the next request can retry (e.g. during an Atlas cold start).
let dbPromise = null;

function connectDb() {
  if (!dbPromise) {
    dbPromise = mongoose.connect(MONGODB_URI).catch((error) => {
      dbPromise = null;
      throw error;
    });
  }
  return dbPromise;
}

// ==========================================
// Middleware
// ==========================================
app.use(cors());
app.use(express.json({ limit: '2mb' }));

// Incoming request logger (helpful for tracking Unity VR / AR payload submissions)
app.use((req, res, next) => {
  const timestamp = new Date().toISOString();
  const sid = req.params && req.params.sessionId ? ` session=${req.params.sessionId}` : '';
  console.log(`[${timestamp}] ${req.method} ${req.originalUrl}${sid}`);
  next();
});

// Root landing route. Registered before the database middleware so it still
// answers (and proves the function boots) even if MongoDB is unreachable.
// When `public/index.html` exists (single-project deploy) the dashboard is served
// here; Vercel usually serves it from the CDN first, this is the fallback.
app.get('/', (req, res) => {
  const indexFile = path.join(__dirname, 'public', 'index.html');
  if (fs.existsSync(indexFile)) return res.sendFile(indexFile);

  res.status(200).json({
    service: 'CoalMineVR Backend',
    status: 'ok',
    database: ['disconnected', 'connected', 'connecting', 'disconnecting'][mongoose.connection.readyState] || 'unknown',
    endpoints: {
      health: '/health',
      sessions: '/api/sessions',
      startSession: '/api/sessions/start',
      report: '/api/sessions/:sessionId/report.pdf'
    }
  });
});

// Local-only static assets (Vercel serves public/** from its CDN instead).
app.use(express.static(path.join(__dirname, 'public'), { index: false }));

// Ensure MongoDB is connected before any data route runs. /health stays open so
// monitoring can still report a degraded database.
app.use(async (req, res, next) => {
  if (req.path === '/health' || req.method === 'OPTIONS') return next();
  try {
    await connectDb();
    return next();
  } catch (error) {
    console.error('MongoDB connection failed:', error.message);
    return res.status(503).json({
      success: false,
      error: 'Database unavailable',
      message: 'The backend could not reach MongoDB. Check MONGODB_URI and Atlas network access.'
    });
  }
});

// ==========================================
// Session Schema & Model
// ==========================================
const competencySchema = new mongoose.Schema(
  {
    code: { type: String, trim: true, default: '' },
    title: { type: String, trim: true, default: '' },
    correct: { type: Boolean, default: false },
    points: { type: Number, default: 0 },
    maxPoints: { type: Number, default: 0 },
    note: { type: String, trim: true, default: '' }
  },
  { _id: false }
);

const eventSchema = new mongoose.Schema(
  {
    eventId: { type: String, trim: true, required: true },
    at: { type: Date, default: Date.now },
    elapsedSeconds: { type: Number, default: 0 },
    phase: { type: String, trim: true, default: '' },
    type: { type: String, trim: true, default: 'event' },
    severity: { type: String, trim: true, default: 'info' },
    title: { type: String, trim: true, default: '' },
    detail: { type: String, trim: true, default: '' },
    points: { type: Number, default: 0 }
  },
  { _id: false }
);

const sessionSchema = new mongoose.Schema(
  {
    sessionId: {
      type: String,
      required: [true, 'sessionId is required'],
      trim: true
    },
    traineeId: {
      type: String,
      required: [true, 'traineeId is required'],
      trim: true
    },
    mode: {
      type: String,
      required: [true, 'mode is required'],
      enum: {
        values: ['AR', 'VR', 'AR / VR'],
        message: 'Invalid mode: "{VALUE}". Mode must be either "AR" or "VR"'
      },
      uppercase: true,
      trim: true
    },
    trainingSession: { type: Boolean, default: false },
    trainingSessionId: { type: String, trim: true },
    scenario: {
      type: String,
      trim: true,
      default: 'UNKNOWN'
    },
    scenarioTitle: {
      type: String,
      trim: true,
      default: ''
    },
    status: {
      type: String,
      enum: {
        values: ['in_progress', 'completed', 'abandoned'],
        message: 'Invalid status: "{VALUE}"'
      },
      default: 'in_progress'
    },
    score: {
      type: Number,
      required: [true, 'score is required'],
      min: [0, 'score cannot be negative'],
      default: 0
    },
    totalAnswered: {
      type: Number,
      required: [true, 'totalAnswered is required'],
      min: [0, 'totalAnswered cannot be negative'],
      default: 0
    },
    percentage: {
      type: Number,
      min: 0,
      max: 100,
      default: 0
    },
    passMark: {
      type: Number,
      min: 0,
      max: 1,
      default: 0.7
    },
    passed: {
      type: Boolean,
      default: false
    },
    startedAt: {
      type: Date,
      default: Date.now
    },
    completedAt: {
      type: Date
    },
    durationSeconds: {
      type: Number,
      min: 0,
      default: 0
    },
    deviceModel: {
      type: String,
      trim: true,
      default: 'Unknown Device'
    },
    deviceOs: {
      type: String,
      trim: true,
      default: ''
    },
    appVersion: {
      type: String,
      trim: true,
      default: ''
    },
    controlMode: {
      type: String,
      trim: true,
      default: ''
    },
    competencies: {
      type: [competencySchema],
      default: []
    },
    events: {
      type: [eventSchema],
      default: []
    },
    outcomeSummary: {
      type: String,
      trim: true,
      default: ''
    },
    errorCount: {
      type: Number,
      min: 0,
      default: 0
    },
    legacy: {
      type: Boolean,
      default: false
    },
    // Kept for backwards compatibility with older dashboard builds / APKs.
    timestamp: {
      type: Date,
      default: Date.now
    }
  },
  {
    versionKey: false,
    timestamps: true
  }
);

// Optimize dashboard queries / enforce idempotency.
// `sparse` keeps older documents (created before session IDs existed) from breaking the index.
sessionSchema.index({ sessionId: 1 }, { unique: true, sparse: true });
sessionSchema.index({ timestamp: -1 });
sessionSchema.index({ trainingSessionId: 1, startedAt: 1 });
sessionSchema.index({ traineeId: 1, timestamp: -1 });
sessionSchema.index({ scenario: 1, timestamp: -1 });
sessionSchema.index({ status: 1, timestamp: -1 });

const Session = mongoose.model('Session', sessionSchema, 'sessions_test');

// ==========================================
// Helpers
// ==========================================
const EVENT_CAP = 1000;
const MAX_EVENTS_PER_REQUEST = 200;

function asString(value, max = 500) {
  if (value === undefined || value === null) return '';
  return String(value).trim().slice(0, max);
}

function asNumber(value, fallback = 0) {
  const n = Number(value);
  return Number.isFinite(n) ? n : fallback;
}

function asDate(value, fallback) {
  if (!value) return fallback;
  const d = new Date(value);
  return Number.isNaN(d.getTime()) ? fallback : d;
}

function normalizeMode(value) {
  return String(value || '').trim().toUpperCase() === 'AR' ? 'AR' : 'VR';
}

function normalizeStatus(value, fallback = 'completed') {
  const s = String(value || '').trim().toLowerCase();
  return ['in_progress', 'completed', 'abandoned'].includes(s) ? s : fallback;
}

function computePercentage(score, total) {
  const t = asNumber(total);
  if (t <= 0) return 0;
  return Math.max(0, Math.min(100, Math.round((asNumber(score) / t) * 10000) / 100));
}

function generateSessionId(prefix = 'CMVR') {
  const now = new Date();
  const stamp = now.toISOString().replace(/[-:TZ.]/g, '').slice(0, 14);
  const rand = Math.floor(0x1000 + Math.random() * 0xefff).toString(16).toUpperCase();
  return `${prefix}-${stamp}-${rand}`;
}

function generateEventId() {
  return `evt-${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 8)}`;
}

function normalizeCompetencies(input) {
  if (!Array.isArray(input)) return [];
  return input.slice(0, 100).map((c) => ({
    code: asString(c && c.code, 40),
    title: asString(c && c.title, 200),
    correct: Boolean(c && c.correct),
    points: asNumber(c && c.points),
    maxPoints: asNumber(c && c.maxPoints),
    note: asString(c && c.note, 1000)
  }));
}

function normalizeEvents(input) {
  if (!Array.isArray(input)) return [];
  return input
    .slice(0, MAX_EVENTS_PER_REQUEST)
    .filter((e) => e && typeof e === 'object')
    .map((e) => ({
      eventId: asString(e.eventId, 80) || generateEventId(),
      at: asDate(e.at, new Date()),
      elapsedSeconds: asNumber(e.elapsedSeconds),
      phase: asString(e.phase, 80),
      type: asString(e.type, 60) || 'event',
      severity: asString(e.severity, 30) || 'info',
      title: asString(e.title, 300),
      detail: asString(e.detail, 3000),
      points: asNumber(e.points)
    }));
}

function mergeEvents(existing, incoming) {
  const list = Array.isArray(existing) ? existing.slice() : [];
  const seen = new Set(list.map((e) => e.eventId));
  for (const evt of incoming) {
    if (!evt || !evt.eventId || seen.has(evt.eventId)) continue;
    seen.add(evt.eventId);
    list.push(evt);
  }
  if (list.length > EVENT_CAP) return list.slice(list.length - EVENT_CAP);
  return list;
}

function parsePagination(query) {
  const page = Math.max(1, parseInt(query.page, 10) || 1);
  const limit = Math.max(1, Math.min(200, parseInt(query.limit, 10) || 50));
  return { page, limit, skip: (page - 1) * limit };
}

function escapeRegex(value) {
  return String(value).replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}

async function findSessionByIdentifier(identifier) {
  const id = asString(identifier, 120);
  if (!id) return null;
  let doc = await Session.findOne({ sessionId: id });
  if (!doc && mongoose.isValidObjectId(id)) doc = await Session.findById(id);
  return doc;
}

function buildCompletionFields(body, options = {}) {
  const score = Math.max(0, asNumber(body.score));
  const totalAnswered = Math.max(0, asNumber(body.totalAnswered));
  const computedPercentage = computePercentage(score, totalAnswered);
  const percentage = body.percentage !== undefined && body.percentage !== null
    ? Math.max(0, Math.min(100, asNumber(body.percentage, computedPercentage)))
    : computedPercentage;
  const passMark = Math.max(0, Math.min(1, asNumber(body.passMark, options.passMark ?? 0.7)));
  const passed = typeof body.passed === 'boolean' ? body.passed : percentage >= passMark * 100;
  const completedAt = asDate(body.completedAt, new Date());
  const startedAt = asDate(body.startedAt, undefined);
  const durationSeconds = body.durationSeconds !== undefined && body.durationSeconds !== null
    ? Math.max(0, asNumber(body.durationSeconds))
    : startedAt
      ? Math.max(0, (completedAt.getTime() - startedAt.getTime()) / 1000)
      : 0;

  return {
    status: normalizeStatus(body.status, options.status || 'completed'),
    score,
    totalAnswered,
    percentage,
    passMark,
    passed,
    completedAt,
    durationSeconds,
    outcomeSummary: asString(body.outcomeSummary, 2000),
    errorCount: Math.max(0, asNumber(body.errorCount)),
    timestamp: completedAt
  };
}

// ==========================================
// API Endpoints
// ==========================================

/**
 * GET /health
 * Returns service status, database connectivity, and uptime.
 * On serverless hosts this also warms the cached MongoDB connection.
 */
app.get('/health', async (req, res) => {
  if (mongoose.connection.readyState === 0) {
    try {
      await Promise.race([
        connectDb(),
        new Promise((resolve, reject) => {
          const timer = setTimeout(() => reject(new Error('connection timeout')), 5000);
          timer.unref && timer.unref();
        })
      ]);
    } catch (error) {
      console.error('Health check MongoDB connection failed:', error.message);
    }
  }

  const dbStates = ['disconnected', 'connected', 'connecting', 'disconnecting'];
  const currentDbState = dbStates[mongoose.connection.readyState] || 'unknown';

  res.status(200).json({
    status: 'ok',
    message: 'CoalMineVR Backend Service is healthy and operational',
    database: currentDbState,
    uptime: `${Math.floor(process.uptime())}s`,
    timestamp: new Date().toISOString()
  });
});

// The same offline payload can be delivered repeatedly. A late start does not
// reopen a session, and a repeated end keeps the original completion time.
app.post('/api/training-sessions', async (req, res) => {
  const { sessionId, traineeId, startedAt, completedAt } = req.body || {};
  const id = asString(sessionId, 120);
  const trainee = asString(traineeId, 120);
  const start = asDate(startedAt);
  const end = asDate(completedAt);
  if (!id.startsWith('CMVR-TRAINING-') || !trainee || !start ||
      (completedAt && (!end || end < start))) {
    return res.status(400).json({ success: false, error: 'Invalid training session' });
  }

  const identity = { sessionId: id, traineeId: trainee, trainingSession: true };
  try {
    await Session.updateOne(identity, {
      $setOnInsert: {
        ...identity, startedAt: start, timestamp: start, mode: 'AR / VR',
        scenario: 'TRAINING', scenarioTitle: 'Training session', status: 'in_progress'
      }
    }, { upsert: true, runValidators: true });

    if (end) {
      await Session.updateOne({ ...identity, status: 'in_progress' }, {
        $set: {
          status: 'completed', completedAt: end, timestamp: end,
          durationSeconds: (end - start) / 1000
        }
      }, { runValidators: true });
    }
    return res.json({ success: true, sessionId: id });
  } catch (error) {
    if (error.code === 11000) {
      // Parallel replays may race to insert the same identity. Retry when the
      // winning record belongs to this trainee; otherwise reject the collision.
      const exists = await Session.exists(identity);
      return res.status(exists ? 503 : 409).json({ success: false, error: 'Session ID already exists' });
    }
    console.error('Error saving training session:', error);
    return res.status(500).json({ success: false, error: 'Failed to save training session' });
  }
});

async function attachTrainingAttempts(rows, full = false) {
  const ids = rows.filter(row => row.trainingSession).map(row => row.sessionId);
  if (!ids.length) return rows;
  let query = Session.find({ trainingSessionId: { $in: ids } }).sort({ startedAt: 1, sessionId: 1 });
  if (!full) query = query.select('trainingSessionId sessionId scenario scenarioTitle mode status score totalAnswered percentage passed passMark durationSeconds startedAt');
  const groups = new Map(ids.map(id => [id, []]));
  for (const attempt of await query.lean()) groups.get(attempt.trainingSessionId).push(attempt);
  return rows.map(row => {
    if (!row.trainingSession) return row;
    const attempts = groups.get(row.sessionId);
    const completed = attempts.filter(attempt => attempt.status === 'completed');
    const score = completed.reduce((sum, attempt) => sum + attempt.score, 0);
    const totalAnswered = completed.reduce((sum, attempt) => sum + attempt.totalAnswered, 0);
    const modes = new Set(attempts.map(attempt => attempt.mode));
    return {
      ...row, attempts, score, totalAnswered, percentage: computePercentage(score, totalAnswered),
      mode: modes.size === 1 ? attempts[0].mode : 'AR / VR',
      durationSeconds: row.status === 'in_progress'
        ? Math.max(0, (Date.now() - new Date(row.startedAt)) / 1000) : row.durationSeconds
    };
  });
}

/**
 * POST /api/sessions/start
 * Creates (or reuses) an in-progress session. Idempotent by sessionId.
 */
app.post('/api/sessions/start', async (req, res) => {
  try {
    const body = req.body || {};
    const sessionId = asString(body.sessionId, 120) || generateSessionId();
    if (sessionId.startsWith('CMVR-TRAINING-')) return res.status(400).json({ success: false, error: 'Invalid drill ID' });
    const startedAt = asDate(body.startedAt || body.timestamp, new Date());
    const traineeId = asString(body.traineeId, 120);
    if (!traineeId) {
      return res.status(400).json({
        success: false,
        error: 'Validation Error',
        details: ['traineeId is required']
      });
    }

    const trainingSessionId = asString(body.trainingSessionId, 120);
    if (trainingSessionId && !await Session.exists({ sessionId: trainingSessionId, traineeId, trainingSession: true })) {
      // Keep the offline queue intact while the parent start is replayed.
      return res.status(503).json({ success: false, error: 'Training session not available yet' });
    }

    const update = {
      $setOnInsert: {
        sessionId,
        traineeId,
        ...(trainingSessionId ? { trainingSessionId } : {}),
        mode: normalizeMode(body.mode),
        scenario: asString(body.scenario, 120) || 'UNKNOWN',
        scenarioTitle: asString(body.scenarioTitle, 300),
        status: 'in_progress',
        score: 0,
        totalAnswered: 0,
        percentage: 0,
        passMark: Math.max(0, Math.min(1, asNumber(body.passMark, 0.7))),
        passed: false,
        startedAt,
        timestamp: startedAt,
        deviceModel: asString(body.deviceModel, 200) || 'Unknown Device',
        deviceOs: asString(body.deviceOs, 120),
        appVersion: asString(body.appVersion, 60),
        controlMode: asString(body.controlMode, 60),
        competencies: [],
        events: [],
        outcomeSummary: '',
        errorCount: 0,
        legacy: false
      }
    };

    let saved;
    try {
      saved = await Session.findOneAndUpdate({ sessionId }, update, {
        upsert: true,
        new: true,
        setDefaultsOnInsert: true,
        runValidators: true
      });
    } catch (err) {
      // Two clients started the same id at once: fall back to the existing document.
      if (err && err.code === 11000) saved = await Session.findOne({ sessionId });
      else throw err;
    }

    console.log(`[Session Started] ${sessionId} | ${saved.traineeId} | ${saved.mode} | ${saved.scenario}`);

    return res.status(201).json({
      success: true,
      message: 'Training session started',
      data: saved
    });
  } catch (error) {
    console.error('Error starting session:', error);
    return res.status(500).json({
      success: false,
      error: 'Internal Server Error',
      message: 'Failed to start session'
    });
  }
});

/**
 * POST /api/sessions/:sessionId/events
 * Appends a batch of telemetry events. Deduplicates by eventId.
 */
app.post('/api/sessions/:sessionId/events', async (req, res) => {
  try {
    const sessionId = asString(req.params.sessionId, 120);
    if (!sessionId || sessionId.startsWith('CMVR-TRAINING-')) {
      return res.status(400).json({ success: false, error: 'Valid drill ID is required' });
    }

    const rawList = Array.isArray(req.body) ? req.body : req.body && req.body.events;
    const incoming = normalizeEvents(rawList);

    let doc = await Session.findOne({ sessionId });
    if (!doc) {
      // The start payload may still be queued offline. Create a stub so events are not lost.
      doc = new Session({
        sessionId,
        traineeId: 'UNKNOWN',
        mode: 'VR',
        scenario: 'UNKNOWN',
        status: 'in_progress',
        startedAt: new Date(),
        timestamp: new Date()
      });
    }

    const before = doc.events.length;
    doc.events = mergeEvents(doc.events, incoming);
    await doc.save();

    const added = doc.events.length - Math.min(before, doc.events.length);

    return res.status(200).json({
      success: true,
      added,
      total: doc.events.length,
      data: doc
    });
  } catch (error) {
    console.error('Error appending session events:', error);
    return res.status(500).json({
      success: false,
      error: 'Internal Server Error',
      message: 'Failed to record session events'
    });
  }
});

/**
 * POST /api/sessions/:sessionId/complete
 * Saves the final result, competencies and any remaining events. Upsert + idempotent.
 */
app.post('/api/sessions/:sessionId/complete', async (req, res) => {
  try {
    const sessionId = asString(req.params.sessionId, 120);
    if (!sessionId || sessionId.startsWith('CMVR-TRAINING-')) {
      return res.status(400).json({ success: false, error: 'Valid drill ID is required' });
    }

    const body = req.body || {};
    const traineeId = asString(body.traineeId, 120);
    const completion = buildCompletionFields(body);

    let doc = await Session.findOne({ sessionId });
    if (!doc) {
      doc = new Session({
        sessionId,
        traineeId: traineeId || 'UNKNOWN',
        mode: normalizeMode(body.mode),
        scenario: asString(body.scenario, 120) || 'UNKNOWN',
        scenarioTitle: asString(body.scenarioTitle, 300),
        startedAt: asDate(body.startedAt, completion.completedAt),
        timestamp: completion.timestamp
      });
    }

    if (traineeId) doc.traineeId = traineeId;
    if (body.mode) doc.mode = normalizeMode(body.mode);
    if (body.scenario) doc.scenario = asString(body.scenario, 120);
    if (body.scenarioTitle) doc.scenarioTitle = asString(body.scenarioTitle, 300);
    if (body.deviceModel) doc.deviceModel = asString(body.deviceModel, 200);
    if (body.deviceOs) doc.deviceOs = asString(body.deviceOs, 120);
    if (body.appVersion) doc.appVersion = asString(body.appVersion, 60);
    if (body.controlMode) doc.controlMode = asString(body.controlMode, 60);
    if (body.startedAt) doc.startedAt = asDate(body.startedAt, doc.startedAt);

    doc.status = completion.status;
    doc.score = completion.score;
    doc.totalAnswered = completion.totalAnswered;
    doc.percentage = completion.percentage;
    doc.passMark = completion.passMark;
    doc.passed = completion.passed;
    doc.completedAt = completion.completedAt;
    doc.durationSeconds = completion.durationSeconds;
    if (completion.outcomeSummary) doc.outcomeSummary = completion.outcomeSummary;
    doc.errorCount = completion.errorCount;
    doc.timestamp = completion.timestamp;
    if (Array.isArray(body.competencies)) doc.competencies = normalizeCompetencies(body.competencies);
    doc.events = mergeEvents(doc.events, normalizeEvents(body.events));

    const saved = await doc.save();

    console.log(
      `[Session Completed] ${sessionId} | ${saved.traineeId} | ${saved.mode}/${saved.scenario} | ` +
        `${saved.score}/${saved.totalAnswered} (${saved.percentage}%) | ${saved.passed ? 'PASS' : 'FAIL'}`
    );

    return res.status(200).json({
      success: true,
      message: 'Training session recorded successfully',
      data: saved
    });
  } catch (error) {
    if (error.name === 'ValidationError') {
      const validationErrors = Object.values(error.errors).map((err) => err.message);
      return res.status(400).json({
        success: false,
        error: 'Validation Error',
        details: validationErrors
      });
    }
    console.error('Error completing session:', error);
    return res.status(500).json({
      success: false,
      error: 'Internal Server Error',
      message: 'Failed to complete session'
    });
  }
});

/**
 * POST /api/sessions/:sessionId/abandon
 * Marks a session as abandoned while preserving partial telemetry.
 */
app.post('/api/sessions/:sessionId/abandon', async (req, res) => {
  try {
    const sessionId = asString(req.params.sessionId, 120);
    if (!sessionId || sessionId.startsWith('CMVR-TRAINING-')) {
      return res.status(400).json({ success: false, error: 'Valid drill ID is required' });
    }

    const body = req.body || {};
    const completion = buildCompletionFields(body, { status: 'abandoned' });

    let doc = await Session.findOne({ sessionId });
    if (!doc) {
      doc = new Session({
        sessionId,
        traineeId: asString(body.traineeId, 120) || 'UNKNOWN',
        mode: normalizeMode(body.mode),
        scenario: asString(body.scenario, 120) || 'UNKNOWN',
        scenarioTitle: asString(body.scenarioTitle, 300),
        startedAt: asDate(body.startedAt, completion.completedAt),
        timestamp: completion.timestamp
      });
    }

    if (body.traineeId) doc.traineeId = asString(body.traineeId, 120);
    if (body.mode) doc.mode = normalizeMode(body.mode);
    if (body.scenario) doc.scenario = asString(body.scenario, 120);
    if (body.scenarioTitle) doc.scenarioTitle = asString(body.scenarioTitle, 300);
    if (body.deviceModel) doc.deviceModel = asString(body.deviceModel, 200);
    if (body.controlMode) doc.controlMode = asString(body.controlMode, 60);
    if (body.startedAt) doc.startedAt = asDate(body.startedAt, doc.startedAt);

    doc.status = 'abandoned';
    doc.score = completion.score;
    doc.totalAnswered = completion.totalAnswered;
    doc.percentage = completion.percentage;
    doc.passMark = completion.passMark;
    doc.passed = false;
    doc.completedAt = completion.completedAt;
    doc.durationSeconds = completion.durationSeconds;
    doc.outcomeSummary = completion.outcomeSummary || 'Session abandoned before completion.';
    doc.errorCount = completion.errorCount;
    doc.timestamp = completion.timestamp;
    if (Array.isArray(body.competencies)) doc.competencies = normalizeCompetencies(body.competencies);
    doc.events = mergeEvents(doc.events, normalizeEvents(body.events));

    const saved = await doc.save();
    console.log(`[Session Abandoned] ${sessionId} | ${saved.traineeId} | ${saved.outcomeSummary}`);

    return res.status(200).json({
      success: true,
      message: 'Training session marked as abandoned',
      data: saved
    });
  } catch (error) {
    console.error('Error abandoning session:', error);
    return res.status(500).json({
      success: false,
      error: 'Internal Server Error',
      message: 'Failed to abandon session'
    });
  }
});

/**
 * GET /api/sessions
 * Paginated / filterable session list for the dashboard.
 */
app.get('/api/sessions', async (req, res) => {
  try {
    const { page, limit, skip } = parsePagination(req.query);
    const query = { trainingSessionId: { $exists: false } };

    if (req.query.traineeId) query.traineeId = new RegExp(escapeRegex(req.query.traineeId), 'i');
    const drillFilter = {};
    if (req.query.mode) drillFilter.mode = String(req.query.mode).toUpperCase();
    if (req.query.scenario) drillFilter.scenario = String(req.query.scenario);
    if (Object.keys(drillFilter).length) {
      const parentIds = await Session.distinct('trainingSessionId', drillFilter);
      query.$and = [{ $or: [drillFilter, { sessionId: { $in: parentIds } }] }];
    }
    if (req.query.status) query.status = String(req.query.status);

    if (req.query.from || req.query.to) {
      query.timestamp = {};
      if (req.query.from) {
        const from = asDate(req.query.from, undefined);
        if (from) query.timestamp.$gte = from;
      }
      if (req.query.to) {
        const to = asDate(req.query.to, undefined);
        if (to) query.timestamp.$lte = to;
      }
      if (Object.keys(query.timestamp).length === 0) delete query.timestamp;
    }

    if (req.query.search) {
      const rx = new RegExp(escapeRegex(req.query.search), 'i');
      query.$or = [{ sessionId: rx }, { traineeId: rx }, { deviceModel: rx }, { scenario: rx }];
    }

    const [data, total] = await Promise.all([
      Session.find(query)
        .select('-events -competencies')
        .sort({ timestamp: -1 })
        .skip(skip)
        .limit(limit)
        .lean(),
      Session.countDocuments(query)
    ]);

    return res.status(200).json({
      success: true,
      count: data.length,
      total,
      page,
      limit,
      pages: Math.max(1, Math.ceil(total / limit)),
      data: await attachTrainingAttempts(data)
    });
  } catch (error) {
    console.error('Error fetching sessions:', error);
    return res.status(500).json({
      success: false,
      error: 'Internal Server Error',
      message: 'Failed to retrieve sessions'
    });
  }
});

/**
 * GET /api/sessions/:sessionId
 * Full session detail (also accepts a Mongo _id for legacy records).
 */
app.get('/api/sessions/:sessionId', async (req, res) => {
  try {
    const doc = await findSessionByIdentifier(req.params.sessionId);
    if (!doc) {
      return res.status(404).json({ success: false, error: 'Session not found' });
    }
    const [data] = await attachTrainingAttempts([doc.toObject()], true);
    return res.status(200).json({ success: true, data });
  } catch (error) {
    console.error('Error fetching session detail:', error);
    return res.status(500).json({
      success: false,
      error: 'Internal Server Error',
      message: 'Failed to retrieve session detail'
    });
  }
});

/**
 * GET /api/sessions/:sessionId/report.pdf
 * Downloads the detailed PDF report for a session.
 */
app.get('/api/sessions/:sessionId/report.pdf', async (req, res) => {
  try {
    const doc = await findSessionByIdentifier(req.params.sessionId);
    if (!doc) {
      return res.status(404).json({ success: false, error: 'Session not found' });
    }

    const [session] = await attachTrainingAttempts([doc.toObject()], true);
    const safeName = String(session.sessionId || session._id || 'session').replace(/[^A-Za-z0-9._-]/g, '_');

    // Buffer the PDF before sending. Serverless platforms (Vercel) can truncate
    // streamed responses, and buffering also lets Content-Length be set.
    const pdfStream = new PassThrough();
    const chunks = [];
    pdfStream.on('data', (chunk) => chunks.push(chunk));
    pdfStream.on('end', () => {
      const buffer = Buffer.concat(chunks);
      res.setHeader('Content-Type', 'application/pdf');
      res.setHeader('Content-Disposition', `attachment; filename="CoalMineVR-${safeName}.pdf"`);
      res.setHeader('Content-Length', buffer.length);
      res.setHeader('Cache-Control', 'no-store');
      res.send(buffer);
    });
    pdfStream.on('error', (err) => {
      console.error('Error generating PDF report:', err);
      if (!res.headersSent) {
        res.status(500).json({ success: false, error: 'Failed to generate report' });
      } else {
        res.end();
      }
    });

    buildSessionReport(session, pdfStream);

    console.log(`[Report Generated] ${safeName}`);
  } catch (error) {
    console.error('Error generating PDF report:', error);
    if (!res.headersSent) {
      return res.status(500).json({
        success: false,
        error: 'Internal Server Error',
        message: 'Failed to generate session report'
      });
    }
    return res.end();
  }
});

/**
 * GET /api/dashboard/results
 * Legacy dashboard endpoint: returns newest-first sessions in a flat array.
 */
app.get('/api/dashboard/results', async (req, res) => {
  try {
    const sessions = await Session.find({ trainingSessionId: { $exists: false } })
      .select('-events -competencies')
      .sort({ timestamp: -1 })
      .limit(1000)
      .lean();

    return res.status(200).json({
      success: true,
      count: sessions.length,
      data: await attachTrainingAttempts(sessions)
    });
  } catch (error) {
    console.error('Error fetching dashboard results:', error);
    return res.status(500).json({
      success: false,
      error: 'Internal Server Error',
      message: 'Failed to retrieve dashboard results'
    });
  }
});

/**
 * POST /api/sessions
 * Legacy ingestion endpoint used by older APK builds that only send the final score.
 */
app.post('/api/sessions', async (req, res) => {
  try {
    const body = req.body || {};
    const traineeId = asString(body.traineeId, 120);
    if (!traineeId) {
      return res.status(400).json({
        success: false,
        error: 'Validation Error',
        details: ['traineeId is required']
      });
    }

    const sessionId = asString(body.sessionId, 120) || generateSessionId('LEGACY');
    if (sessionId.startsWith('CMVR-TRAINING-')) return res.status(400).json({ success: false, error: 'Invalid drill ID' });
    const completion = buildCompletionFields(body, { passMark: 0.7 });
    const when = asDate(body.timestamp, completion.completedAt);

    const doc = new Session({
      sessionId,
      traineeId,
      mode: normalizeMode(body.mode),
      scenario: asString(body.scenario, 120) || 'LEGACY_CLIENT',
      scenarioTitle: asString(body.scenarioTitle, 300) || 'Legacy client submission',
      status: 'completed',
      score: completion.score,
      totalAnswered: completion.totalAnswered,
      percentage: completion.percentage,
      passMark: completion.passMark,
      passed: completion.passed,
      startedAt: when,
      completedAt: when,
      durationSeconds: completion.durationSeconds,
      deviceModel: asString(body.deviceModel, 200) || 'Unknown Device',
      deviceOs: asString(body.deviceOs, 120),
      appVersion: asString(body.appVersion, 60),
      controlMode: asString(body.controlMode, 60),
      competencies: normalizeCompetencies(body.competencies),
      events: normalizeEvents(body.events),
      outcomeSummary: asString(body.outcomeSummary, 2000) || 'Legacy score-only submission.',
      errorCount: Math.max(0, asNumber(body.errorCount)),
      legacy: true,
      timestamp: when
    });

    const saved = await doc.save();
    console.log(
      `[Legacy Session Saved] ${saved.sessionId} | ${saved.traineeId} | ${saved.mode} | ` +
        `${saved.score}/${saved.totalAnswered}`
    );

    return res.status(201).json({
      success: true,
      message: 'Training session recorded successfully',
      data: saved
    });
  } catch (error) {
    if (error.name === 'ValidationError') {
      const validationErrors = Object.values(error.errors).map((err) => err.message);
      return res.status(400).json({
        success: false,
        error: 'Validation Error',
        details: validationErrors
      });
    }
    console.error('Error saving legacy session:', error);
    return res.status(500).json({
      success: false,
      error: 'Internal Server Error',
      message: 'Failed to record session'
    });
  }
});

// 404 Handler for undefined routes
app.use((req, res) => {
  res.status(404).json({
    success: false,
    error: 'Route not found'
  });
});

// ==========================================
// Database Connection & Server Start
// ==========================================
async function startServer() {
  try {
    console.log('Connecting to MongoDB...');
    await connectDb();
    console.log(' MongoDB connected successfully.');

    app.listen(PORT, () => {
      console.log(`===============================================`);
      console.log(` CoalMineVR Trainer Dashboard API Server`);
      console.log(` Server URL : http://localhost:${PORT}`);
      console.log(` Health Check: http://localhost:${PORT}/health`);
      console.log(` Sessions    : http://localhost:${PORT}/api/sessions`);
      console.log(` Dashboard   : http://localhost:${PORT}/api/dashboard/results`);
      console.log(` PDF Reports : http://localhost:${PORT}/api/sessions/:sessionId/report.pdf`);
      console.log(`===============================================`);
    });
  } catch (error) {
    console.error('❌ Failed to connect to MongoDB:', error.message);
    if (process.env.VERCEL) {
      // On Vercel, process.exit() kills the whole function and every route then
      // returns an opaque 500 FUNCTION_INVOCATION_FAILED. Keep the process alive
      // so /health reports "disconnected" and data routes return a clear 503.
      console.error('Continuing without MongoDB. /health will report the degraded state.');
    } else {
      console.error('Make sure MongoDB is running locally or check your MONGODB_URI in the .env file.');
      process.exit(1);
    }
  }
}

// Graceful shutdown handling
process.on('SIGINT', async () => {
  console.log('\nShutting down server...');
  await mongoose.connection.close();
  console.log('MongoDB connection closed. Process terminated.');
  process.exit(0);
});

// Local / Render / Railway: start listening directly.
// Vercel: detects this file as the Express app and invokes the exported app.
if (require.main === module) {
  startServer();
}

module.exports = app;
module.exports.connectDb = connectDb;
