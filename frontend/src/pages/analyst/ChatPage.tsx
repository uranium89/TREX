import { useCallback, useEffect, useRef, useState } from 'react';

import {
  Alert,
  App,
  Button,
  Card,
  Checkbox,
  Collapse,
  Drawer,
  Input,
  Modal,
  Select,
  Space,
  Tag,
  Typography
} from 'antd';
import { Link } from 'react-router-dom';

import {
  createChatConversation,
  getChatConversation,
  listChatConversations,
  searchChatReferences,
  sendChatMessage
} from '../../api/chat';
import { listIntents } from '../../api/governance';
import type {
  ChatConversationDetail,
  ChatConversationSummary,
  ChatReference,
  ChatReferenceItem,
  IntentView
} from '../../api/types';
import StatusBadge from '../../components/common/StatusBadge';
import { formatUtc, shortId } from '../../lib/format';

const { Text, Paragraph } = Typography;

const ALL_VALUE = '__all__';
const AGENTS = ['mainagent', 'planner', 'worker', 'goals', 'retester'];
const GUID_PATTERN =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export default function ChatPage() {
  const { message } = App.useApp();
  const [conversations, setConversations] = useState<ChatConversationSummary[]>([]);
  const [selected, setSelected] = useState<ChatConversationDetail | null>(null);
  const [agentFilter, setAgentFilter] = useState(ALL_VALUE);
  const [messageText, setMessageText] = useState('');
  const [injectAsHint, setInjectAsHint] = useState(false);
  const [references, setReferences] = useState<ChatReference[]>([]);
  const [mentionResults, setMentionResults] = useState<ChatReferenceItem[]>([]);
  const [todo, setTodo] = useState<IntentView[]>([]);
  const [todoOpen, setTodoOpen] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [createOpen, setCreateOpen] = useState(false);
  const [newAgent, setNewAgent] = useState('mainagent');
  const [newTitle, setNewTitle] = useState('');
  const mentionAbort = useRef<AbortController | null>(null);
  const mentionTimer = useRef<ReturnType<typeof setTimeout> | null>(null);
  const selectedIdRef = useRef<string | null>(null);

  const effectiveAgentFilter =
    agentFilter === ALL_VALUE ? undefined : agentFilter;

  const selectConversation = useCallback(
    async (id: string, signal?: AbortSignal) => {
      setError(null);
      try {
        const detail = await getChatConversation(id, signal);
        if (signal?.aborted) {
          return;
        }

        setSelected(detail);
        selectedIdRef.current = id;
        setReferences([]);
        setMentionResults([]);
        setTodoOpen(false);
        setTodo([]);
        if (detail.conversation.engagementId) {
          try {
            const intents = await listIntents(
              detail.conversation.engagementId,
              signal
            );
            if (!signal?.aborted) {
              setTodo(intents);
            }
          } catch {
            // Todo is advisory; a failure leaves the drawer empty.
          }
        }
      } catch (caught) {
        if (!signal?.aborted) {
          setError(
            caught instanceof Error
              ? caught.message
              : 'The conversation could not be loaded.'
          );
        }
      }
    },
    []
  );

  const load = useCallback(
    async (signal?: AbortSignal) => {
      try {
        const result = await listChatConversations(effectiveAgentFilter, signal);
        if (signal?.aborted) {
          return;
        }

        setConversations(result);
        const first = result[0] as ChatConversationSummary | undefined;
        if (selectedIdRef.current === null && first !== undefined) {
          void selectConversation(first.id, signal);
        }
      } catch (caught) {
        if (!signal?.aborted) {
          setError(
            caught instanceof Error
              ? caught.message
              : 'Conversations could not be loaded.'
          );
        }
      }
    },
    [effectiveAgentFilter, selectConversation]
  );

  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  useEffect(
    () => () => {
      mentionAbort.current?.abort();
      if (mentionTimer.current !== null) {
        clearTimeout(mentionTimer.current);
      }
    },
    []
  );

  async function handleCreate(): Promise<void> {
    setBusy(true);
    setError(null);
    try {
      const created = await createChatConversation({
        agentId: newAgent,
        title: newTitle.trim().length > 0 ? newTitle.trim() : null
      });
      setCreateOpen(false);
      setNewTitle('');
      message.success('Conversation created.');
      await load();
      await selectConversation(created.id);
    } catch (caught) {
      setError(
        caught instanceof Error ? caught.message : 'The conversation could not be created.'
      );
    } finally {
      setBusy(false);
    }
  }

  function scheduleMentionSearch(text: string): void {
    const at = text.lastIndexOf('@');
    if (at < 0) {
      setMentionResults([]);
      return;
    }

    const query = text.slice(at + 1);
    if (query.includes(' ') || query.includes('\n')) {
      setMentionResults([]);
      return;
    }

    if (mentionTimer.current !== null) {
      clearTimeout(mentionTimer.current);
    }

    mentionAbort.current?.abort();
    const controller = new AbortController();
    mentionAbort.current = controller;
    mentionTimer.current = setTimeout(() => {
      void searchChatReferences(
        selected?.conversation.engagementId,
        query,
        controller.signal
      )
        .then((items) => {
          if (!controller.signal.aborted) {
            setMentionResults(items);
          }
        })
        .catch(() => {
          if (!controller.signal.aborted) {
            setMentionResults([]);
          }
        });
    }, 150);
  }

  function handleComposerChange(value: string): void {
    setMessageText(value);
    scheduleMentionSearch(value);
  }

  function addReference(item: ChatReferenceItem): void {
    if (
      GUID_PATTERN.test(item.id) &&
      !references.some(
        (reference) => reference.kind === item.kind && reference.id === item.id
      )
    ) {
      setReferences((current) => [
        ...current,
        { kind: item.kind, id: item.id, label: item.label }
      ]);
    }

    setMessageText((current) => current.slice(0, current.lastIndexOf('@')));
    setMentionResults([]);
  }

  async function handleSend(): Promise<void> {
    if (selected === null || messageText.trim().length === 0) {
      return;
    }

    setBusy(true);
    setError(null);
    try {
      const detail = await sendChatMessage(selected.conversation.id, {
        content: messageText.trim(),
        injectAsHint,
        references
      });
      setSelected(detail);
      setMessageText('');
      setReferences([]);
      setMentionResults([]);
      await load();
    } catch (caught) {
      // Advisory hint denials (403) surface inline; the draft text is retained.
      setError(
        caught instanceof Error ? caught.message : 'The message could not be sent.'
      );
    } finally {
      setBusy(false);
    }
  }

  function handleComposerKeyDown(
    event: React.KeyboardEvent<HTMLTextAreaElement>
  ): void {
    if (event.key === 'Enter' && !event.shiftKey) {
      event.preventDefault();
      void handleSend();
    }
  }

  return (
    <main>
      <div
        style={{
          display: 'grid',
          gridTemplateColumns: 'minmax(280px, 360px) 1fr',
          gap: 24,
          alignItems: 'start'
        }}
      >
        <Card title="Chat" aria-label="Conversations">
          <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
            <div>
              <label htmlFor="chat-agent-filter">Agent</label>
              <Select
                id="chat-agent-filter"
                aria-label="Agent filter"
                value={agentFilter}
                onChange={(value) => {
                  setAgentFilter(value);
                  setSelected(null);
                  selectedIdRef.current = null;
                }}
                options={[
                  { value: ALL_VALUE, label: 'All agents' },
                  ...AGENTS.map((agent) => ({ value: agent, label: agent }))
                ]}
                style={{ width: '100%' }}
              />
            </div>
            <Space>
              <Text type="secondary">{conversations.length} total</Text>
              <Button
                size="small"
                onClick={() => {
                  setNewAgent(effectiveAgentFilter ?? 'mainagent');
                  setCreateOpen(true);
                }}
              >
                + New
              </Button>
            </Space>
            {conversations.length === 0 ? (
              <Text type="secondary">No conversations yet.</Text>
            ) : (
              <ul style={{ listStyle: 'none', margin: 0, padding: 0 }}>
                {conversations.map((conversation) => (
                  <li key={conversation.id}>
                    <Button
                      block
                      type={
                        selected?.conversation.id === conversation.id
                          ? 'primary'
                          : 'text'
                      }
                      onClick={() =>
                        void selectConversation(conversation.id)
                      }
                      style={{ textAlign: 'left', height: 'auto', padding: '8px 12px' }}
                    >
                      <span style={{ display: 'block' }}>
                        <Text strong>{conversation.title}</Text>
                        <span
                          style={{ display: 'block', fontSize: 12, opacity: 0.75 }}
                        >
                          {conversation.agentId} · {conversation.messageCount} msgs ·{' '}
                          {formatUtc(conversation.updatedAtUtc)}
                        </span>
                      </span>
                    </Button>
                  </li>
                ))}
              </ul>
            )}
          </Space>
        </Card>

        <section aria-label="Conversation">
          {selected === null ? (
            <Card title="Advisory operator chat">
              <Paragraph type="secondary">
                Ask about findings, assets, or traffic. Chat cannot authorize scope
                changes, approvals, or tool registration. Create or select a
                conversation.
              </Paragraph>
              {error !== null ? (
                <Alert type="error" showIcon role="alert" title={error} />
              ) : null}
            </Card>
          ) : (
            <Card
              title={selected.conversation.title}
              aria-label="Conversation"
              extra={<Tag>Side question</Tag>}
            >
              <Paragraph type="secondary">
                Agent <Text strong>{selected.conversation.agentId}</Text>
                {selected.conversation.engagementId ? (
                  <>
                    {' '}
                    ·{' '}
                    <Link
                      to={`/engagements/${selected.conversation.engagementId}`}
                    >
                      engagement {shortId(selected.conversation.engagementId)}
                    </Link>
                  </>
                ) : null}
              </Paragraph>

              <div aria-live="polite">
                {selected.messages.map((chatMessage) => (
                  <article
                    key={chatMessage.id}
                    style={{
                      border: '1px solid',
                      borderRadius: 8,
                      padding: 12,
                      marginBottom: 12,
                      background:
                        chatMessage.role === 'User' ? undefined : 'rgba(37,99,235,0.04)'
                    }}
                  >
                    <Text type="secondary" style={{ fontSize: 12 }}>
                      {chatMessage.role} · {formatUtc(chatMessage.createdAtUtc)}
                    </Text>
                    <Paragraph style={{ marginBottom: 4, whiteSpace: 'pre-wrap' }}>
                      {chatMessage.content}
                    </Paragraph>
                    {chatMessage.references.length > 0 ? (
                      <Space wrap size={4} style={{ marginBottom: 8 }}>
                        {chatMessage.references.map((reference) => (
                          <Tag key={`${reference.kind}-${reference.id}`}>
                            {reference.kind}: {reference.label}
                          </Tag>
                        ))}
                      </Space>
                    ) : null}
                    {chatMessage.toolTraces.length > 0 ? (
                      <Collapse
                        items={[
                          {
                            key: chatMessage.id,
                            label: `${chatMessage.toolTraces.length} tool call(s)`,
                            children: (
                              <Space orientation="vertical" size="small">
                                {chatMessage.toolTraces.map((trace, index) => (
                                  <Space key={index} wrap>
                                    <Tag>{trace.tool}</Tag>
                                    <StatusBadge status={trace.status} />
                                    <Text>{trace.summary}</Text>
                                  </Space>
                                ))}
                              </Space>
                            )
                          }
                        ]}
                      />
                    ) : null}
                  </article>
                ))}
              </div>

              <div>
                {references.length > 0 ? (
                  <Space wrap style={{ marginBottom: 12 }}>
                    {references.map((reference) => (
                      <Tag
                        key={`${reference.kind}-${reference.id}`}
                        closable
                        onClose={() =>
                          setReferences((current) =>
                            current.filter(
                              (candidate) =>
                                !(
                                  candidate.kind === reference.kind &&
                                  candidate.id === reference.id
                                )
                            )
                          )
                        }
                      >
                        {reference.kind}: {reference.label} ✕
                      </Tag>
                    ))}
                  </Space>
                ) : null}
                <label htmlFor="chat-input">Message</label>
                <Input.TextArea
                  id="chat-input"
                  rows={3}
                  value={messageText}
                  onChange={(event) => handleComposerChange(event.target.value)}
                  onKeyDown={handleComposerKeyDown}
                  placeholder="Type a message, @ to reference records, Enter to send"
                />
                {mentionResults.length > 0 ? (
                  <ul
                    role="listbox"
                    aria-label="Referenced records"
                    style={{ listStyle: 'none', margin: '8px 0', padding: 0 }}
                  >
                    {mentionResults.map((item) => (
                      <li key={`${item.kind}-${item.id}`}>
                        <Button
                          type="text"
                          size="small"
                          onClick={() => addReference(item)}
                        >
                          <Tag>{item.kind}</Tag> {item.label}{' '}
                          <Text type="secondary">{item.subtitle}</Text>
                        </Button>
                      </li>
                    ))}
                  </ul>
                ) : null}
                <Space wrap style={{ marginTop: 12 }}>
                  <Checkbox
                    checked={injectAsHint}
                    onChange={(event) => setInjectAsHint(event.target.checked)}
                  >
                    Inject as advisory hint
                  </Checkbox>
                  <Button type="primary" loading={busy} onClick={() => void handleSend()}>
                    Send
                  </Button>
                  <Button onClick={() => setTodoOpen(true)}>
                    Todo ({todo.length})
                  </Button>
                </Space>
                {error !== null ? (
                  <Alert
                    type="error"
                    showIcon
                    role="alert"
                    title={error}
                    style={{ marginTop: 12 }}
                  />
                ) : null}
              </div>
            </Card>
          )}
        </section>
      </div>

      <Modal
        title="New conversation"
        open={createOpen}
        onCancel={() => setCreateOpen(false)}
        onOk={() => void handleCreate()}
        okText="Create"
        confirmLoading={busy}
        destroyOnHidden
      >
        <div style={{ marginBottom: 16 }}>
          <label htmlFor="new-conversation-agent">Agent</label>
          <Select
            id="new-conversation-agent"
            aria-label="Agent"
            value={newAgent}
            onChange={setNewAgent}
            options={AGENTS.map((agent) => ({ value: agent, label: agent }))}
            style={{ width: '100%' }}
          />
        </div>
        <div>
          <label htmlFor="new-conversation-title">Title (optional)</label>
          <Input
            id="new-conversation-title"
            value={newTitle}
            onChange={(event) => setNewTitle(event.target.value)}
            placeholder="Conversation title"
          />
        </div>
      </Modal>

      <Drawer
        title="Planner todo"
        open={todoOpen}
        onClose={() => setTodoOpen(false)}
        size={440}
        destroyOnHidden
      >
        <Paragraph type="secondary">
          Recorded planner intents for the selected conversation.
        </Paragraph>
        {todo.length === 0 ? (
          <Text type="secondary">No planner intents recorded.</Text>
        ) : (
          <ul style={{ margin: 0, paddingLeft: 18 }}>
            {todo.map((intent) => (
              <li key={intent.id} style={{ marginBottom: 8 }}>
                <StatusBadge status={intent.status} /> {intent.kind}{' '}
                {intent.goal}
              </li>
            ))}
          </ul>
        )}
      </Drawer>
    </main>
  );
}
