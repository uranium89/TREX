import { useCallback, useEffect, useState } from 'react';

import { Alert, Button, Card, Space, Table, Typography } from 'antd';
import type { ColumnsType } from 'antd/es/table';

import { downloadBlob } from '../../api/client';
import {
  downloadFindingsExport,
  downloadReport,
  getReportPreview
} from '../../api/governance';
import type { ReportFinding, ReportModel } from '../../api/types';
import PageSkeleton from '../common/PageSkeleton';
import StatusBadge from '../common/StatusBadge';
import { formatUtc } from '../../lib/format';

const { Title, Paragraph, Text } = Typography;

/**
 * Server-generated report preview plus report/findings-export downloads.
 * Downloads are fetched as credentialed blobs; no tokens appear in URLs.
 */
export default function ReportsAndExportPanel({
  engagementId
}: {
  engagementId: string;
}) {
  const [report, setReport] = useState<ReportModel | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [downloading, setDownloading] = useState<string | null>(null);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError(null);
      try {
        const result = await getReportPreview(engagementId, signal);
        if (!signal?.aborted) {
          setReport(result);
        }
      } catch (caught) {
        if (!signal?.aborted) {
          setError(
            caught instanceof Error ? caught.message : 'The report could not be built.'
          );
        }
      } finally {
        if (!signal?.aborted) {
          setLoading(false);
        }
      }
    },
    [engagementId]
  );

  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  async function handleDownload(
    key: string,
    download: () => Promise<{ blob: Blob; fileName: string }>
  ): Promise<void> {
    setDownloading(key);
    setError(null);
    try {
      const result = await download();
      downloadBlob(result.blob, result.fileName);
    } catch (caught) {
      setError(
        caught instanceof Error ? caught.message : 'The download failed. Please retry.'
      );
    } finally {
      setDownloading(null);
    }
  }

  if (loading) {
    return <PageSkeleton cards={2} rows={4} label="Building report preview…" />;
  }

  if (error !== null && report === null) {
    return (
      <Alert
        type="error"
        showIcon
        role="alert"
        title={error}
        action={
          <Button size="small" onClick={() => void load()}>
            Retry
          </Button>
        }
      />
    );
  }

  if (report === null) {
    return null;
  }

  const findingColumns: ColumnsType<ReportFinding> = [
    { title: 'Title', dataIndex: 'title', key: 'title' },
    {
      title: 'Status',
      dataIndex: 'status',
      key: 'status',
      render: (value: string) => <StatusBadge status={value} />
    },
    {
      title: 'CVSS',
      dataIndex: 'cvssScore',
      key: 'cvssScore',
      render: (value: number) => value.toFixed(1)
    },
    {
      title: 'Target',
      key: 'target',
      render: (_value: unknown, finding) =>
        `${finding.affectedHost}:${finding.affectedPort}`
    },
    {
      title: 'CWE',
      dataIndex: 'cweId',
      key: 'cweId',
      render: (value: string | null) => value ?? '—'
    },
    {
      title: 'Latest retest',
      dataIndex: 'latestRetest',
      key: 'latestRetest',
      render: (value: string | null) => value ?? '—'
    }
  ];

  return (
    <Card title="Report" aria-label="Report">
      {error !== null ? (
        <Alert
          type="error"
          showIcon
          role="alert"
          title={error}
          style={{ marginBottom: 16 }}
        />
      ) : null}
      <Space orientation="vertical" size="large" style={{ width: '100%' }}>
        <div
          style={{
            display: 'grid',
            gridTemplateColumns: 'repeat(auto-fit, minmax(280px, 1fr))',
            gap: 24
          }}
        >
          <Card title={report.engagementName}>
            <Paragraph type="secondary">
              State {report.state} · Generated {formatUtc(report.generatedAtUtc)}
            </Paragraph>
            <Paragraph type="secondary" style={{ fontSize: 12 }}>
              RoE {report.roeReference ?? 'none'}
              {report.roeValidFromUtc !== null ? (
                <>
                  {' '}
                  · {formatUtc(report.roeValidFromUtc)} –{' '}
                  {report.roeValidUntilUtc !== null
                    ? formatUtc(report.roeValidUntilUtc)
                    : ''}
                </>
              ) : null}
            </Paragraph>
            <Title level={5}>Scope</Title>
            {report.scopeRules.length === 0 ? (
              <Text type="secondary">No approved scope rules.</Text>
            ) : (
              <ul>
                {report.scopeRules.map((rule) => (
                  <li key={rule}>
                    <Text code>{rule}</Text>
                  </li>
                ))}
              </ul>
            )}
          </Card>

          <Card title="Downloads">
            <Paragraph type="secondary">
              Downloads are generated server-side and require report/export
              authorization.
            </Paragraph>
            <Space wrap>
              <Button
                loading={downloading === 'pdf'}
                onClick={() =>
                  void handleDownload('pdf', () =>
                    downloadReport(engagementId, 'pdf')
                  )
                }
              >
                PDF
              </Button>
              <Button
                loading={downloading === 'markdown'}
                onClick={() =>
                  void handleDownload('markdown', () =>
                    downloadReport(engagementId, 'markdown')
                  )
                }
              >
                Markdown
              </Button>
              <Button
                loading={downloading === 'html'}
                onClick={() =>
                  void handleDownload('html', () =>
                    downloadReport(engagementId, 'html')
                  )
                }
              >
                HTML
              </Button>
              <Button
                loading={downloading === 'json'}
                onClick={() =>
                  void handleDownload('json', () =>
                    downloadFindingsExport(engagementId, 'json')
                  )
                }
              >
                JSON
              </Button>
              <Button
                loading={downloading === 'sarif'}
                onClick={() =>
                  void handleDownload('sarif', () =>
                    downloadFindingsExport(engagementId, 'sarif')
                  )
                }
              >
                SARIF
              </Button>
            </Space>
          </Card>
        </div>

        <div>
          <Title level={5}>Findings ({report.findings.length})</Title>
          {report.findings.length === 0 ? (
            <Text type="secondary">No findings recorded.</Text>
          ) : (
            <Table<ReportFinding>
              rowKey="title"
              aria-label="Report findings"
              size="small"
              pagination={false}
              columns={findingColumns}
              dataSource={report.findings}
            />
          )}
        </div>
      </Space>
    </Card>
  );
}
