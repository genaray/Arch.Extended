/** The metrics: how to connect the inspector to Prometheus, OpenTelemetry and dotnet-counters, and a table of everything it exports. */

import { h } from '../lib/dom.js';
import { number } from '../lib/format.js';
import { toggleMember } from '../lib/model.js';
import { formatValue, summarize, unitName } from '../lib/units.js';
import { codeBlock, copyButton, dataTable, downloadLink, emptyState, section, segmented, snapshotNotice } from '../lib/ui.js';

const DEFAULT_METER = 'Arch.Extended.Inspector';

const TARGETS = [
  { value: 'prometheus', label: 'Prometheus' },
  { value: 'opentelemetry', label: 'OpenTelemetry' },
  { value: 'counters', label: 'dotnet-counters' }
];

const COLUMNS = [
  { key: 'name', title: 'Metric', className: 'nowrap', value: metric => metric.name, render: nameCell },
  { key: 'type', title: 'Type', value: metric => metric.type, render: metric => metric.type },
  { key: 'unit', title: 'Unit', render: metric => unitName(metric.unit) },
  { key: 'latest', title: 'Latest', className: 'nowrap', render: latestCell },
  { key: 'description', title: 'Description', render: metric => h('span', { class: 'muted' }, metric.description) }
];

/**
 * Renders the view. A saved snapshot has no metrics, so it shows a notice instead.
 *
 * @param {object} state The state of the server.
 * @param {object} ctx The context of the dashboard: the choices of the user (ui), the data of the poller (store) and the ways to change them.
 * @returns {HTMLElement} The content of the view.
 */
export function render(state, ctx) {
  const { ui } = ctx;
  if (ui.recording) {
    return snapshotNotice('Metrics');
  }

  const data = ctx.store.metrics;
  const meterName = data?.meter ?? DEFAULT_METER;

  return h('div', { class: 'view-stack' },
    section(
      {
        title: 'Connect your tools',
        hint: 'Everything the inspector measures is also exported as metrics, so it can sit next to the rest of your monitoring.',
        actions: segmented({ label: 'Tool', options: TARGETS, value: ui.metricsTarget, onChange: target => ctx.set(() => { ui.metricsTarget = target; }) })
      },
      connection(ui.metricsTarget, meterName),
      h('div', { class: 'actions-row' },
        downloadLink('/api/grafana-dashboard.json', 'arch-inspector-grafana.json', 'Download Grafana dashboard', true),
        h('a', { class: 'btn btn--quiet', href: '/metrics', target: '_blank', rel: 'noopener' }, 'Open /metrics'),
        h('span', { class: 'muted' }, 'Grafana: Dashboards, New, Import, then pick your Prometheus.'))),
    section({
      flush: true,
      title: 'Exposed metrics',
      hint: data ? `${number(data.metrics.length)} metrics from the meter ${meterName}` : undefined,
      actions: h('input', {
        class: 'field',
        type: 'search',
        placeholder: 'Filter metrics',
        'aria-label': 'Filter metrics',
        'data-focus-key': 'metrics-filter',
        value: ui.metricsFilter,
        onInput: event => ctx.set(() => { ui.metricsFilter = event.target.value; })
      })
    }, metricsTable(data, ctx)));
}

/**
 * The instructions and the code to connect one tool.
 *
 * @param {string} target The tool: 'prometheus', 'opentelemetry' or 'counters'.
 * @param {string} meterName The name of the meter the metrics belong to.
 * @returns {HTMLElement} The instructions.
 */
function connection(target, meterName) {
  const snippets = {
    prometheus: [
      'Add the inspector as a scrape target, it answers on /metrics:',
      `scrape_configs:
  - job_name: arch-inspector
    scrape_interval: 5s
    static_configs:
      - targets: ['${location.host}']`
    ],
    opentelemetry: [
      'Metrics are published through System.Diagnostics.Metrics, so any OpenTelemetry exporter can pick them up:',
      `services.AddOpenTelemetry()
    .WithMetrics(metrics => metrics
        .AddMeter("${meterName}")
        .AddOtlpExporter());`
    ],
    counters: [
      'Watch the numbers in a terminal without any setup:',
      `dotnet-counters monitor --process-id <pid> --counters ${meterName}`
    ]
  };
  const [text, code] = snippets[target];

  return h('div', {}, h('p', { class: 'muted snippet-intro' }, text), codeBlock(code));
}

/**
 * The table of the exported metrics that match the filter, a metric with several series can be opened to list them.
 *
 * @param {object|null} data The metrics of the server, null while they are loading.
 * @param {object} ctx The context of the dashboard.
 * @returns {HTMLElement} The table or a message.
 */
function metricsTable(data, ctx) {
  if (!data) {
    return emptyState('Loading the metrics…', 'chart');
  }

  const { ui } = ctx;
  const filter = ui.metricsFilter.trim().toLowerCase();
  const rows = data.metrics.filter(metric => `${metric.name} ${metric.sourceName} ${metric.description}`.toLowerCase().includes(filter));
  if (rows.length === 0) {
    return emptyState('No metric matches the filter.', 'search');
  }

  const toggle = metric => ctx.set(() => toggleMember(ui.expandedMetrics, metric.name));
  const columns = COLUMNS.map(column => (column.key === 'latest' ? { ...column, render: metric => latestCell(metric, toggle, ui.expandedMetrics.has(metric.name)) } : column));

  return dataTable({
    label: 'Exposed metrics',
    columns,
    rows,
    sort: ui.metricsSort,
    onSort: sort => ctx.set(() => { ui.metricsSort = sort; }),
    rowDetail: metric => (ui.expandedMetrics.has(metric.name) ? seriesList(metric) : null)
  });
}

/** The name of a metric with a button that copies it. */
function nameCell(metric) {
  return h('span', { class: 'copy-name' },
    h('code', { title: `Instrument: ${metric.sourceName}` }, metric.name),
    copyButton(metric.name, `Copy ${metric.name}`));
}

/**
 * The latest value of a metric. A metric with several series is a button that lists them.
 *
 * @param {object} metric The metric.
 * @param {(metric: object) => void} [toggle] Opens or closes the list of series, without it the cell is plain text.
 * @param {boolean} [expanded] Whether the list is open.
 * @returns {string|HTMLElement} The cell content.
 */
function latestCell(metric, toggle, expanded) {
  const summary = summarize(metric);
  if (metric.series.length <= 1 || !toggle) {
    return summary;
  }

  return h('button', {
    class: 'link-button',
    type: 'button',
    'aria-expanded': String(expanded),
    'data-focus-key': `series-${metric.name}`,
    onClick: () => toggle(metric)
  }, expanded ? 'Hide series' : summary);
}

/** The series of a metric with their labels and values. */
function seriesList(metric) {
  return h('ul', { class: 'series' }, metric.series.map(series =>
    h('li', {},
      h('code', {}, labelText(series.labels)),
      h('span', { class: 'muted' }, series.value === null ? `${number(series.count)} values, sum ${formatValue(metric.unit, series.sum)}` : formatValue(metric.unit, series.value)))));
}

/**
 * The labels of a series in the form Prometheus writes them.
 *
 * @param {object} labels The labels by name.
 * @returns {string} The text.
 */
function labelText(labels) {
  const entries = Object.entries(labels);
  return entries.length === 0 ? '(no labels)' : entries.map(([key, value]) => `${key}="${value}"`).join(' ');
}
