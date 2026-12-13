import { Card, Col, Row, Skeleton } from 'antd';

interface PageSkeletonProps {
  rows?: number;
  cards?: number;
  label?: string;
}

/** Loading placeholder mirroring `PageSkeleton.razor`, with an accessible status label. */
export default function PageSkeleton({
  rows = 4,
  cards = 0,
  label = 'Loading…'
}: PageSkeletonProps) {
  return (
    <div role="status" aria-live="polite" aria-label={label}>
      <span className="sr-only">{label}</span>
      {cards > 0 ? (
        <Row gutter={[16, 16]} style={{ marginBottom: 16 }}>
          {Array.from({ length: cards }, (_, index) => (
            <Col key={index} xs={24} sm={12} lg={Math.floor(24 / Math.max(cards, 1)) || 4}>
              <Card>
                <Skeleton active paragraph={{ rows: 2 }} />
              </Card>
            </Col>
          ))}
        </Row>
      ) : null}
      {rows > 0 ? <Skeleton active paragraph={{ rows }} /> : null}
    </div>
  );
}
