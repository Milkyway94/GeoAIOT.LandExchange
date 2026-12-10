// Package kafka phát và tiêu thụ sự kiện nghiệp vụ trên Kafka 3.7 (bảng 13.3; ADR-006) theo
// hợp đồng contracts/events/catalog.yaml.
//
// Thư viện Kafka: github.com/twmb/franz-go. Lý do: thuần Go (không cgo như
// confluent-kafka-go, nên build tĩnh, ảnh container gọn), hỗ trợ đầy đủ giao thức
// Kafka 3.x gồm producer idempotent bật sẵn, consumer group cooperative, commit tay theo
// bản ghi; segmentio/kafka-go thiếu producer idempotent và ít được bảo trì hơn.
package kafka

import "strings"

// Quy ước tên theo catalog.yaml (transport.kafka, trạng thái de_xuat).
const (
	topicPrefix      = "gddd.domain."
	deadLetterPrefix = "gddd.domain.dlt."
)

// TopicForEvent trả topic của sự kiện: gddd.domain.<tiền tố tên sự kiện>.
func TopicForEvent(eventName string) string {
	p, _, _ := strings.Cut(eventName, ".")
	return topicPrefix + p
}

// DeadLetterTopic trả topic dead letter của service tiêu thụ: gddd.domain.dlt.<service>.
func DeadLetterTopic(service string) string {
	return deadLetterPrefix + service
}

// Header của bản ghi Kafka do thư viện đặt.
const (
	HeaderEventID      = "event_id"
	HeaderEventName    = "event_name"
	HeaderEventVersion = "event_version"
	HeaderRequestID    = "request_id"
	HeaderContentType  = "content-type"

	// Header thêm khi chuyển vào dead letter.
	HeaderDLTError     = "dlt.error"
	HeaderDLTTopic     = "dlt.source_topic"
	HeaderDLTPartition = "dlt.source_partition"
	HeaderDLTOffset    = "dlt.source_offset"
	HeaderDLTAttempts  = "dlt.attempts"
	HeaderDLTConsumer  = "dlt.consumer"
	HeaderDLTFailedAt  = "dlt.failed_at"
)
