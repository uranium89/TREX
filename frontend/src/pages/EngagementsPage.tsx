import { useCallback, useEffect, useState } from 'react';

import {
  Alert,
  App,
  Button,
  Card,
  Drawer,
  Form,
  Input,
  InputNumber,
  Modal,
  Select,
  Space,
  Table,
  Tabs,
  Tag,
  Typography
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { Link, useNavigate } from 'react-router-dom';

import {
  archiveEngagement,
  createCategory,
  createWorkspaceEngagement,
  deleteCategory,
  getConcurrency,
  listArchives,
  listCategories,
  listEngagementWorkspace,
  listTemplates,
  restoreArchive,
  setConcurrency,
  toggleStar,
  transitionEngagement
} from '../api/governance';
import { ENGAGEMENT_STATES } from '../api/types';
import type {
  EngagementArchiveSummary,
  EngagementCategory,
  EngagementState,
  EngagementWorkspaceRow,
  TemplateListItem
} from '../api/types';
import ConfirmActionModal from '../components/common/ConfirmActionModal';
import PageSkeleton from '../components/common/PageSkeleton';
import StatusBadge from '../components/common/StatusBadge';
import QuickUrlScanModal from '../components/engagements/QuickUrlScanModal';
import { formatUtc, shortId } from '../lib/format';

const { Title, Text } = Typography;

const ALL_VALUE = 'all';
const PAGE_SIZE_OPTIONS = [20, 50, 100];

interface PendingConfirm {
  title: string;
  description?: string;
  confirmLabel: string;
  destructive?: boolean;
  action: () => Promise<void>;
}

interface CreateTaskValues {
  name: string;
  description?: string;
  goal?: string;
  categoryId?: string;
  templateId?: string;
}

export default function EngagementsPage() {
  const { message } = App.useApp();
  const navigate = useNavigate();
  const [createForm] = Form.useForm<CreateTaskValues>();

  const [activeTab, setActiveTab] = useState<'current' | 'archived'>('current');
  const [searchText, setSearchText] = useState('');
  const [appliedQuery, setAppliedQuery] = useState('');
  const [statusFilter, setStatusFilter] = useState<string>(ALL_VALUE);
  const [categoryFilter, setCategoryFilter] = useState<string>(ALL_VALUE);
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [rows, setRows] = useState<EngagementWorkspaceRow[]>([]);
  const [total, setTotal] = useState(0);
  const [selectedRowKeys, setSelectedRowKeys] = useState<React.Key[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [categories, setCategories] = useState<EngagementCategory[]>([]);
  const [templates, setTemplates] = useState<TemplateListItem[]>([]);
  const [archives, setArchives] = useState<EngagementArchiveSummary[]>([]);
  const [archivesLoading, setArchivesLoading] = useState(false);
  const [busy, setBusy] = useState(false);
  const [pendingConfirm, setPendingConfirm] = useState<PendingConfirm | null>(null);

  const [drawerOpen, setDrawerOpen] = useState(false);
  const [quickScanOpen, setQuickScanOpen] = useState(false);
  const [creating, setCreating] = useState(false);
  const [createError, setCreateError] = useState<string | null>(null);

  const [concurrencyOpen, setConcurrencyOpen] = useState(false);
  const [maxWorkers, setMaxWorkers] = useState(1);
  const [concurrencyError, setConcurrencyError] = useState<string | null>(null);

  const [categoriesOpen, setCategoriesOpen] = useState(false);
  const [categoryName, setCategoryName] = useState('');
  const [categoryColor, setCategoryColor] = useState('#2563eb');
  const [categoriesError, setCategoriesError] = useState<string | null>(null);

  const loadWorkspace = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setLoadError(null);
      try {
        const result = await listEngagementWorkspace(
          {
            archived: false,
            page,
            pageSize,
            q: appliedQuery || undefined,
            status:
              statusFilter === ALL_VALUE
                ? undefined
                : (statusFilter as EngagementState),
            categoryId: categoryFilter === ALL_VALUE ? undefined : categoryFilter
          },
          signal
        );
        if (!signal?.aborted) {
          setRows(result.items);
          setTotal(result.total);
          setSelectedRowKeys([]);
        }
      } catch (caught) {
        if (!signal?.aborted) {
          setLoadError(
            caught instanceof Error ? caught.message : 'Tasks could not be loaded.'
          );
        }
      } finally {
        if (!signal?.aborted) {
          setLoading(false);
        }
      }
    },
    [appliedQuery, categoryFilter, page, pageSize, statusFilter]
  );

  const loadArchives = useCallback(async (signal?: AbortSignal) => {
    setArchivesLoading(true);
    try {
      const result = await listArchives(signal);
      if (!signal?.aborted) {
        setArchives(result);
      }
    } catch (caught) {
      if (!signal?.aborted) {
        message.error(
          caught instanceof Error ? caught.message : 'Archives could not be loaded.'
        );
      }
    } finally {
      if (!signal?.aborted) {
        setArchivesLoading(false);
      }
    }
  }, [message]);

  useEffect(() => {
    const controller = new AbortController();
    void loadWorkspace(controller.signal);
    return () => controller.abort();
  }, [loadWorkspace]);

  useEffect(() => {
    let cancelled = false;
    void (async () => {
      try {
        const [categoryList, templateList] = await Promise.all([
          listCategories(),
          listTemplates()
        ]);
        if (!cancelled) {
          setCategories(categoryList);
          setTemplates(templateList);
        }
      } catch {
        // Filter/create options degrade gracefully; the task list still loads.
      }
    })();
    return () => {
      cancelled = true;
    };
  }, []);

  useEffect(() => {
    if (activeTab === 'archived') {
      const controller = new AbortController();
      void loadArchives(controller.signal);
      return () => controller.abort();
    }

    return undefined;
  }, [activeTab, loadArchives]);

  async function reloadCategories(): Promise<void> {
    setCategories(await listCategories());
  }

  async function handleToggleStar(row: EngagementWorkspaceRow): Promise<void> {
    try {
      const updated = await toggleStar(row.id);
      setRows((current) =>
        current.map((candidate) => (candidate.id === updated.id ? updated : candidate))
      );
    } catch (caught) {
      message.error(
        caught instanceof Error ? caught.message : 'The star toggle failed.'
      );
      await loadWorkspace();
    }
  }

  async function executeConfirmed(): Promise<void> {
    if (pendingConfirm === null) {
      return;
    }

    setBusy(true);
    try {
      await pendingConfirm.action();
    } catch (caught) {
      // Surface the failure and reconcile with authoritative server state.
      message.error(caught instanceof Error ? caught.message : 'The action failed.');
      await loadWorkspace();
      if (activeTab === 'archived') {
        await loadArchives();
      }
    } finally {
      setBusy(false);
    }
  }

  function promptTransition(row: EngagementWorkspaceRow, action: string): void {
    setPendingConfirm({
      title:
        action === 'pause'
          ? `Pause '${row.name}'?`
          : action === 'resume'
            ? `Resume '${row.name}'?`
            : `Abort '${row.name}'?`,
      description: `This submits an audited ${action} lifecycle transition for task ${shortId(row.id)}.`,
      confirmLabel: `Confirm ${action}`,
      destructive: action === 'abort',
      action: async () => {
        await transitionEngagement(row.id, action);
        message.success(`Task ${action}d.`);
        await loadWorkspace();
      }
    });
  }

  function promptArchive(row: EngagementWorkspaceRow): void {
    setPendingConfirm({
      title: `Archive '${row.name}'?`,
      description:
        'Archiving creates an encrypted archive snapshot and removes the task from active lists.',
      confirmLabel: 'Archive task',
      action: async () => {
        await archiveEngagement(row.id);
        message.success('Task archived.');
        await loadWorkspace();
      }
    });
  }

  function promptRestore(archive: EngagementArchiveSummary): void {
    setPendingConfirm({
      title: `Restore archive ${shortId(archive.id)}?`,
      description:
        'Restoring creates a new Draft engagement that still requires Rules of Engagement approval.',
      confirmLabel: 'Restore as Draft',
      action: async () => {
        await restoreArchive(archive.id);
        message.success('Archive restored as a Draft task.');
        await loadArchives();
        await loadWorkspace();
      }
    });
  }

  function promptDeleteCategory(category: EngagementCategory): void {
    setPendingConfirm({
      title: `Delete category '${category.name}'?`,
      description:
        'Existing tasks keep their data, but the category assignment will be removed.',
      confirmLabel: 'Delete category',
      destructive: true,
      action: async () => {
        setCategoriesError(null);
        try {
          await deleteCategory(category.id);
          await reloadCategories();
          message.success(`Category '${category.name}' deleted.`);
          await loadWorkspace();
        } catch (caught) {
          setCategoriesError(
            caught instanceof Error ? caught.message : 'The category could not be deleted.'
          );
        }
      }
    });
  }

  async function handleCreate(values: CreateTaskValues): Promise<void> {
    setCreating(true);
    setCreateError(null);
    try {
      const created = await createWorkspaceEngagement({
        name: values.name.trim(),
        description: values.description?.trim() ? values.description.trim() : null,
        goal: values.goal?.trim() ? values.goal.trim() : null,
        categoryId: values.categoryId ?? null,
        templateId: values.templateId ?? null
      });
      setDrawerOpen(false);
      createForm.resetFields();
      message.success(`Draft '${created.name}' created.`);
      navigate(`/engagements/${created.id}`);
    } catch (caught) {
      setCreateError(
        caught instanceof Error ? caught.message : 'The task could not be created.'
      );
    } finally {
      setCreating(false);
    }
  }

  async function openConcurrency(): Promise<void> {
    setConcurrencyError(null);
    setConcurrencyOpen(true);
    try {
      const settings = await getConcurrency();
      setMaxWorkers(settings.maxConcurrentWorkers);
    } catch (caught) {
      setConcurrencyError(
        caught instanceof Error ? caught.message : 'Concurrency settings could not be loaded.'
      );
    }
  }

  async function saveConcurrency(): Promise<void> {
    setBusy(true);
    setConcurrencyError(null);
    try {
      const settings = await setConcurrency(maxWorkers);
      setMaxWorkers(settings.maxConcurrentWorkers);
      setConcurrencyOpen(false);
      message.success('Concurrency updated.');
    } catch (caught) {
      setConcurrencyError(
        caught instanceof Error ? caught.message : 'Concurrency could not be saved.'
      );
    } finally {
      setBusy(false);
    }
  }

  async function addCategory(): Promise<void> {
    setCategoriesError(null);
    if (categoryName.trim().length === 0) {
      setCategoriesError('Enter a category name.');
      return;
    }

    setBusy(true);
    try {
      await createCategory(categoryName.trim(), categoryColor.trim() || '#2563eb');
      setCategoryName('');
      await reloadCategories();
      message.success('Category added.');
    } catch (caught) {
      setCategoriesError(
        caught instanceof Error ? caught.message : 'The category could not be added.'
      );
    } finally {
      setBusy(false);
    }
  }

  const columns: ColumnsType<EngagementWorkspaceRow> = [
    {
      title: 'ID',
      dataIndex: 'id',
      key: 'id',
      render: (value: string) => (
        <Text code style={{ fontSize: 12 }}>
          {shortId(value)}
        </Text>
      )
    },
    {
      title: 'Name',
      dataIndex: 'name',
      key: 'name',
      render: (_value: string, row) => (
        <Space>
          <Button
            type="text"
            size="small"
            aria-label={`${row.isStarred ? 'Unstar' : 'Star'} ${row.name}`}
            onClick={() => void handleToggleStar(row)}
          >
            {row.isStarred ? '★' : '☆'}
          </Button>
          <Link to={`/engagements/${row.id}`}>{row.name}</Link>
          {row.targetUrl ? (
            <Tag color="geekblue" title={row.targetUrl}>
              {targetHost(row.targetUrl)}
            </Tag>
          ) : null}
          {row.categoryName ? <Tag color={row.categoryColorHex ?? undefined}>{row.categoryName}</Tag> : null}
        </Space>
      )
    },
    {
      title: 'Description',
      dataIndex: 'description',
      key: 'description',
      render: (value: string | null) => value ?? '—'
    },
    {
      title: 'Goal',
      dataIndex: 'goal',
      key: 'goal',
      render: (value: string | null) => value ?? '—'
    },
    {
      title: 'Status',
      dataIndex: 'state',
      key: 'state',
      render: (value: string) => <StatusBadge status={value} />
    },
    {
      title: 'Goal progress',
      key: 'progress',
      render: (_value: unknown, row) => `${row.completedGoals} / ${row.totalGoals}`
    },
    {
      title: 'Findings C/H/M/L',
      key: 'findings',
      render: (_value: unknown, row) => (
        <Space size={4}>
          <StatusBadge status="Critical" label={String(row.criticalCount)} />
          <StatusBadge status="High" label={String(row.highCount)} />
          <StatusBadge status="Medium" label={String(row.mediumCount)} />
          <StatusBadge status="Low" label={String(row.lowCount)} />
        </Space>
      )
    },
    {
      title: 'Actions',
      key: 'actions',
      render: (_value: unknown, row) => (
        <Space wrap>
          <Button size="small" onClick={() => navigate(`/engagements/${row.id}`)}>
            View
          </Button>
          {row.state === 'Running' ? (
            <Button size="small" disabled={busy} onClick={() => promptTransition(row, 'pause')}>
              Pause
            </Button>
          ) : row.state === 'Paused' ? (
            <Button size="small" disabled={busy} onClick={() => promptTransition(row, 'resume')}>
              Resume
            </Button>
          ) : null}
          {row.state === 'Completed' || row.state === 'Aborted' ? (
            <Button size="small" disabled={busy} onClick={() => promptArchive(row)}>
              Archive
            </Button>
          ) : null}
          {row.state !== 'Completed' && row.state !== 'Aborted' ? (
            <Button danger size="small" disabled={busy} onClick={() => promptTransition(row, 'abort')}>
              Abort
            </Button>
          ) : null}
        </Space>
      )
    }
  ];

  const archiveColumns: ColumnsType<EngagementArchiveSummary> = [
    {
      title: 'Archive',
      dataIndex: 'id',
      key: 'id',
      render: (value: string) => (
        <Text code style={{ fontSize: 12 }}>
          {shortId(value)}
        </Text>
      )
    },
    {
      title: 'Engagement',
      dataIndex: 'engagementId',
      key: 'engagementId',
      render: (value: string) => (
        <Text code style={{ fontSize: 12 }}>
          {shortId(value)}
        </Text>
      )
    },
    {
      title: 'Status',
      dataIndex: 'status',
      key: 'status',
      render: (value: string) => <StatusBadge status={value} />
    },
    {
      title: 'Created (UTC)',
      dataIndex: 'createdAtUtc',
      key: 'createdAtUtc',
      render: (value: string) => formatUtc(value)
    },
    {
      title: 'Restored',
      dataIndex: 'restoredEngagementId',
      key: 'restoredEngagementId',
      render: (value: string | null) =>
        value ? (
          <Text code style={{ fontSize: 12 }}>
            {shortId(value)}
          </Text>
        ) : (
          '—'
        )
    },
    {
      title: 'Action',
      key: 'actions',
      render: (_value: unknown, archive) =>
        archive.status === 'Verified' && archive.restoredEngagementId === null ? (
          <Button size="small" disabled={busy} onClick={() => promptRestore(archive)}>
            Restore as Draft
          </Button>
        ) : (
          <Text type="secondary" style={{ fontSize: 12 }}>
            Restored
          </Text>
        )
    }
  ];

  return (
    <main>
      <Space orientation="vertical" size="large" style={{ width: '100%' }}>
        <div
          style={{
            display: 'flex',
            flexWrap: 'wrap',
            alignItems: 'center',
            gap: 12
          }}
        >
          <Title level={2} style={{ margin: 0, flex: 1 }}>
            Tasks
          </Title>
          <Button onClick={() => void openConcurrency()}>Concurrency</Button>
          <Button
            onClick={() => {
              setCategoriesError(null);
              setCategoriesOpen(true);
            }}
          >
            Category management
          </Button>
          <Button type="primary" onClick={() => setDrawerOpen(true)}>
            New task
          </Button>
          <Button type="primary" ghost onClick={() => setQuickScanOpen(true)}>
            Scan Website URL
          </Button>
        </div>

        <Tabs
          activeKey={activeTab}
          onChange={(key) => setActiveTab(key === 'archived' ? 'archived' : 'current')}
          items={[
            { key: 'current', label: 'Current' },
            { key: 'archived', label: 'Archived' }
          ]}
        />

        {activeTab === 'current' ? (
          <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
            <Card aria-label="Task filters">
              <Space wrap>
                <Input.Search
                  id="task-search"
                  placeholder="Name, goal, description, or ID"
                  aria-label="Search tasks"
                  allowClear
                  value={searchText}
                  onChange={(event) => setSearchText(event.target.value)}
                  onSearch={(value) => {
                    setAppliedQuery(value);
                    setPage(1);
                  }}
                  onClear={() => {
                    setSearchText('');
                    setAppliedQuery('');
                    setPage(1);
                  }}
                  style={{ width: 320 }}
                />
                <label htmlFor="task-status-filter">Status</label>
                <Select
                  id="task-status-filter"
                  aria-label="Status"
                  value={statusFilter}
                  onChange={(value) => {
                    setStatusFilter(value);
                    setPage(1);
                  }}
                  options={[
                    { value: ALL_VALUE, label: 'All statuses' },
                    ...ENGAGEMENT_STATES.map((state) => ({
                      value: state,
                      label: state
                    }))
                  ]}
                  style={{ width: 180 }}
                />
                <label htmlFor="task-category-filter">Category</label>
                <Select
                  id="task-category-filter"
                  aria-label="Category"
                  value={categoryFilter}
                  onChange={(value) => {
                    setCategoryFilter(value);
                    setPage(1);
                  }}
                  options={[
                    { value: ALL_VALUE, label: 'All categories' },
                    ...categories.map((category) => ({
                      value: category.id,
                      label: category.name
                    }))
                  ]}
                  style={{ width: 180 }}
                />
                <Text>{total} matching tasks</Text>
              </Space>
            </Card>

            {loading && rows.length === 0 ? (
              <PageSkeleton rows={5} label="Loading tasks…" />
            ) : loadError !== null ? (
              <Alert
                type="error"
                showIcon
                role="alert"
                title="Could not load tasks"
                description={loadError}
                action={
                  <Button size="small" onClick={() => void loadWorkspace()}>
                    Retry
                  </Button>
                }
              />
            ) : rows.length === 0 ? (
              <Alert
                type="info"
                showIcon
                title="No tasks match these filters."
                action={
                  <Button size="small" onClick={() => setDrawerOpen(true)}>
                    Create a task
                  </Button>
                }
              />
            ) : (
              <Card>
                <Table<EngagementWorkspaceRow>
                  rowKey="id"
                  aria-label="Tenant tasks"
                  columns={columns}
                  dataSource={rows}
                  loading={loading}
                  rowSelection={{
                    selectedRowKeys,
                    onChange: (keys) => setSelectedRowKeys(keys)
                  }}
                  pagination={{
                    current: page,
                    pageSize,
                    total,
                    showSizeChanger: true,
                    pageSizeOptions: PAGE_SIZE_OPTIONS,
                    onChange: (nextPage, nextPageSize) => {
                      setPage(nextPage);
                      setPageSize(nextPageSize);
                    }
                  }}
                />
              </Card>
            )}
          </Space>
        ) : archivesLoading && archives.length === 0 ? (
          <PageSkeleton rows={4} label="Loading archives…" />
        ) : (
          <Card>
            <Table<EngagementArchiveSummary>
              rowKey="id"
              aria-label="Engagement archives"
              columns={archiveColumns}
              dataSource={archives}
              loading={archivesLoading}
              pagination={false}
            />
          </Card>
        )}
      </Space>

      <Drawer
        title="New task"
        open={drawerOpen}
        onClose={() => setDrawerOpen(false)}
        size={480}
        destroyOnHidden
        footer={
          <Space style={{ display: 'flex', justifyContent: 'flex-end' }}>
            <Button onClick={() => setDrawerOpen(false)}>Cancel</Button>
            <Button
              type="primary"
              loading={creating}
              onClick={() => void createForm.submit()}
            >
              {creating ? 'Creating…' : 'Create draft'}
            </Button>
          </Space>
        }
      >
        <Typography.Paragraph type="secondary">
          The task is always created as a Draft. No work starts automatically.
        </Typography.Paragraph>
        {createError !== null ? (
          <Alert
            type="error"
            showIcon
            role="alert"
            title={createError}
            style={{ marginBottom: 16 }}
          />
        ) : null}
        <Form
          form={createForm}
          layout="vertical"
          onFinish={(values) => void handleCreate(values)}
        >
          <Form.Item
            label="Name"
            name="name"
            rules={[{ required: true, message: 'Enter a task name.' }]}
          >
            <Input id="drawer-name" maxLength={200} autoComplete="off" />
          </Form.Item>
          <Form.Item label="Description (optional)" name="description">
            <Input.TextArea id="drawer-description" maxLength={500} rows={3} />
          </Form.Item>
          <Form.Item label="Goal (optional)" name="goal">
            <Input.TextArea id="drawer-goal" maxLength={1000} rows={3} />
          </Form.Item>
          <Form.Item label="Category (optional)" name="categoryId">
            <Select
              id="drawer-category"
              aria-label="Category"
              placeholder="No category"
              allowClear
              options={categories.map((category) => ({
                value: category.id,
                label: category.name
              }))}
            />
          </Form.Item>
          <Form.Item
            label="Template (optional)"
            name="templateId"
            extra="Templates never copy authorization, approvals, or credentials."
          >
            <Select
              id="drawer-template"
              aria-label="Template"
              placeholder="No template"
              allowClear
              options={templates.map((template) => ({
                value: template.id,
                label: `${template.name} (v${template.version})`
              }))}
            />
          </Form.Item>
        </Form>
      </Drawer>

      <Modal
        title="Concurrent workers"
        open={concurrencyOpen}
        onCancel={() => {
          if (!busy) {
            setConcurrencyOpen(false);
          }
        }}
        onOk={() => void saveConcurrency()}
        okText="Save"
        confirmLoading={busy}
        destroyOnHidden
      >
        {concurrencyError !== null ? (
          <Alert
            type="error"
            showIcon
            role="alert"
            title={concurrencyError}
            style={{ marginBottom: 16 }}
          />
        ) : null}
        <label htmlFor="concurrency-value">Maximum concurrent workers</label>
        <div>
          <InputNumber
            id="concurrency-value"
            min={1}
            max={100}
            value={maxWorkers}
            onChange={(value) => setMaxWorkers(value ?? 1)}
          />
        </div>
      </Modal>

      <Modal
        title="Category management"
        open={categoriesOpen}
        onCancel={() => {
          if (!busy) {
            setCategoriesOpen(false);
          }
        }}
        footer={<Button onClick={() => setCategoriesOpen(false)}>Done</Button>}
        destroyOnHidden
        width={640}
      >
        {categoriesError !== null ? (
          <Alert
            type="error"
            showIcon
            role="alert"
            title={categoriesError}
            style={{ marginBottom: 16 }}
          />
        ) : null}
        <Space wrap style={{ marginBottom: 16 }}>
          <Input
            id="category-name"
            aria-label="Category name"
            placeholder="Category name"
            value={categoryName}
            onChange={(event) => setCategoryName(event.target.value)}
            maxLength={80}
            style={{ width: 220 }}
          />
          <Input
            id="category-color"
            aria-label="Category color"
            placeholder="#2563eb"
            value={categoryColor}
            onChange={(event) => setCategoryColor(event.target.value)}
            style={{ width: 140 }}
          />
          <Button type="primary" disabled={busy} onClick={() => void addCategory()}>
            Add category
          </Button>
        </Space>
        <Table<EngagementCategory>
          rowKey="id"
          aria-label="Categories"
          size="small"
          pagination={false}
          dataSource={categories}
          columns={[
            { title: 'Name', dataIndex: 'name', key: 'name' },
            {
              title: 'Color',
              dataIndex: 'colorHex',
              key: 'colorHex',
              render: (value: string) => <Tag color={value}>{value}</Tag>
            },
            {
              title: 'Action',
              key: 'actions',
              render: (_value: unknown, category) => (
                <Button
                  danger
                  size="small"
                  disabled={busy}
                  onClick={() => promptDeleteCategory(category)}
                >
                  Delete
                </Button>
              )
            }
          ]}
        />
      </Modal>

      <ConfirmActionModal
        open={pendingConfirm !== null}
        title={pendingConfirm?.title ?? ''}
        description={pendingConfirm?.description}
        confirmLabel={pendingConfirm?.confirmLabel ?? 'Confirm'}
        destructive={pendingConfirm?.destructive ?? false}
        busy={busy}
        onConfirm={() => executeConfirmed()}
        onCancel={() => setPendingConfirm(null)}
      />

      <QuickUrlScanModal
        open={quickScanOpen}
        onClose={() => setQuickScanOpen(false)}
        onCreated={(engagementId) => {
          void loadWorkspace();
          navigate(`/engagements/${engagementId}`);
        }}
      />
    </main>
  );
}

function targetHost(targetUrl: string): string {
  try {
    return new URL(targetUrl).host;
  } catch {
    return targetUrl;
  }
}
