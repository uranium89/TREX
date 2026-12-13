import { useEffect, useRef, useState } from 'react';

import { Alert, Empty, Input, Listy, Modal, Space, Spin, Tag, Typography } from 'antd';
import { useNavigate } from 'react-router-dom';

import { searchGlobal } from '../../api/governance';
import type { GlobalSearchResultItem } from '../../api/types';

const { Text } = Typography;

interface GlobalSearchModalProps {
  open: boolean;
  onClose: () => void;
}

/**
 * Ctrl/Cmd+K quick search over `GET /api/governance/search?q=` with a 150 ms
 * debounce and AbortController cancellation, mirroring GlobalSearchModal.razor.
 */
export default function GlobalSearchModal({ open, onClose }: GlobalSearchModalProps) {
  const navigate = useNavigate();
  const [query, setQuery] = useState('');
  const [results, setResults] = useState<GlobalSearchResultItem[]>([]);
  const [searching, setSearching] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [activeIndex, setActiveIndex] = useState(0);
  const abortRef = useRef<AbortController | null>(null);
  const debounceRef = useRef<ReturnType<typeof setTimeout> | null>(null);

  useEffect(() => {
    if (!open) {
      setQuery('');
      setResults([]);
      setError(null);
      setSearching(false);
      setActiveIndex(0);
      abortRef.current?.abort();
      if (debounceRef.current !== null) {
        clearTimeout(debounceRef.current);
      }
    }
  }, [open]);

  useEffect(
    () => () => {
      abortRef.current?.abort();
      if (debounceRef.current !== null) {
        clearTimeout(debounceRef.current);
      }
    },
    []
  );

  function runSearch(nextQuery: string): void {
    abortRef.current?.abort();
    if (nextQuery.trim().length === 0) {
      setResults([]);
      setSearching(false);
      setError(null);
      return;
    }

    const controller = new AbortController();
    abortRef.current = controller;
    setSearching(true);
    setError(null);
    setActiveIndex(0);
    void searchGlobal(nextQuery, controller.signal)
      .then((response) => {
        if (!controller.signal.aborted) {
          setResults(response.items);
        }
      })
      .catch((caught: unknown) => {
        if (!controller.signal.aborted) {
          setError(caught instanceof Error ? caught.message : 'Search failed.');
          setResults([]);
        }
      })
      .finally(() => {
        if (!controller.signal.aborted) {
          setSearching(false);
        }
      });
  }

  function handleQueryChange(nextQuery: string): void {
    setQuery(nextQuery);
    if (debounceRef.current !== null) {
      clearTimeout(debounceRef.current);
    }

    debounceRef.current = setTimeout(() => runSearch(nextQuery), 150);
  }

  function openResult(item: GlobalSearchResultItem): void {
    onClose();
    navigate(item.route);
  }

  function handleKeyDown(event: React.KeyboardEvent): void {
    if (event.key === 'ArrowDown') {
      event.preventDefault();
      setActiveIndex((current) => Math.min(current + 1, results.length - 1));
    } else if (event.key === 'ArrowUp') {
      event.preventDefault();
      setActiveIndex((current) => Math.max(current - 1, 0));
    } else if (event.key === 'Enter') {
      const item = results[activeIndex];
      if (item !== undefined) {
        event.preventDefault();
        openResult(item);
      }
    }
  }

  return (
    <Modal
      open={open}
      onCancel={onClose}
      footer={null}
      title="Search"
      destroyOnHidden
      width={640}
    >
      <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
        <Input
          autoFocus
          placeholder="Search tasks and navigation…"
          value={query}
          onChange={(event) => handleQueryChange(event.target.value)}
          onKeyDown={handleKeyDown}
          aria-label="Search tasks and navigation"
        />
        {searching ? (
          <div role="status" aria-live="polite">
            <Spin size="small" /> Searching…
          </div>
        ) : error !== null ? (
          <Alert type="error" showIcon role="alert" title={error} />
        ) : query.trim().length === 0 ? (
          <Text type="secondary">
            Type an engagement name or ID, or a page such as “findings”.
          </Text>
        ) : results.length === 0 ? (
          <Empty description="No matches in this tenant." image={Empty.PRESENTED_IMAGE_SIMPLE} />
        ) : (
          <Listy
            items={results}
            rowKey="route"
            itemRender={(item, index) => (
              <div
                onClick={() => openResult(item)}
                style={{
                  cursor: 'pointer',
                  padding: '8px 12px',
                  borderRadius: 6,
                  background: index === activeIndex ? 'rgba(37, 99, 235, 0.08)' : undefined
                }}
              >
                <Space align="center" style={{ width: '100%' }}>
                  <Tag>{item.kind}</Tag>
                  <span style={{ flex: 1, minWidth: 0 }}>
                    <span style={{ display: 'block' }}>{item.title}</span>
                    {item.subtitle.length > 0 ? (
                      <Text type="secondary" style={{ display: 'block', fontSize: 12 }}>
                        {item.subtitle}
                      </Text>
                    ) : null}
                  </span>
                  <Text code style={{ fontSize: 12 }}>
                    {item.route}
                  </Text>
                </Space>
              </div>
            )}
          />
        )}
        <Text type="secondary" style={{ fontSize: 12 }}>
          ↑ ↓ to move · Enter to open · Esc to close
        </Text>
      </Space>
    </Modal>
  );
}
