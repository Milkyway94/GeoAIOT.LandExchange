// Package rabbitmq phát và tiêu thụ tác vụ nền trên RabbitMQ theo
// contracts/events/rabbitmq.yaml: exchange tác vụ gddd.tasks, dead letter exchange gddd.dlx,
// quorum queue có x-delivery-limit.
//
// Theo bảng 13.3 và ADR-006, RabbitMQ chỉ cho tác vụ nền và gửi thông báo; sự kiện nghiệp vụ
// đi Kafka (gói kafka). Thư viện: github.com/rabbitmq/amqp091-go, client chính thức do nhóm
// RabbitMQ bảo trì.
package rabbitmq

import (
	"fmt"

	amqp "github.com/rabbitmq/amqp091-go"
)

// Tên exchange theo rabbitmq.yaml.
const (
	TasksExchange      = "gddd.tasks"
	DeadLetterExchange = "gddd.dlx"
	// DeadLetterQueue là hàng đợi gom thông điệp chết. CẦN CHỐT: EV-05 — ai đọc và hiện ở đâu.
	DeadLetterQueue = "gddd.tasks.dlq"
)

// DeliveryLimit là x-delivery-limit = 5 trong consumer_policy: lần giao đầu cộng 5 lần giao
// lại, quá số đó vào gddd.dlx.
const DeliveryLimit = 5

// Exchange là một exchange cần khai báo.
type Exchange struct {
	Name    string
	Kind    string
	Durable bool
}

// Queue là một hàng đợi cần khai báo và các khoá định tuyến gắn vào exchange.
type Queue struct {
	Name               string
	Exchange           string
	Bindings           []string
	DeadLetterExchange string
}

// Topology là toàn bộ khai báo.
type Topology struct {
	Exchanges []Exchange
	Queues    []Queue
}

// NotificationChannels là các kênh gửi thông báo trong rabbitmq.yaml (lấy từ enum
// notification_channel).
var NotificationChannels = []string{"zalo", "sms", "email", "in_app"}

// DefaultTopology dựng khai báo khớp contracts/events/rabbitmq.yaml (test đối chiếu tệp).
func DefaultTopology() Topology {
	t := Topology{
		Exchanges: []Exchange{
			{Name: TasksExchange, Kind: amqp.ExchangeDirect, Durable: true},
			{Name: DeadLetterExchange, Kind: amqp.ExchangeTopic, Durable: true},
		},
	}
	for _, ch := range NotificationChannels {
		t.Queues = append(t.Queues, Queue{
			Name:               "notification.dispatch." + ch,
			Exchange:           TasksExchange,
			Bindings:           []string{ch},
			DeadLetterExchange: DeadLetterExchange,
		})
	}
	t.Queues = append(t.Queues, Queue{
		Name:     DeadLetterQueue,
		Exchange: DeadLetterExchange,
		Bindings: []string{"#"},
	})
	return t
}

// queueArgs: mọi hàng đợi là quorum queue (queue_type: quorum). Hàng đợi có dead letter
// exchange mang x-delivery-limit; hàng đợi dead letter không có giới hạn giao lại.
//
// Lưu ý vận hành: từ RabbitMQ 4.0 quorum queue có giới hạn giao lại mặc định 20 khi không khai
// báo; hàng đợi dead letter không có dead letter exchange, nên consumer của nó (EV-05) không
// được nack requeue quá 20 lần, nếu không thông điệp bị bỏ.
func (q Queue) queueArgs() amqp.Table {
	args := amqp.Table{amqp.QueueTypeArg: amqp.QueueTypeQuorum}
	if q.DeadLetterExchange != "" {
		args["x-dead-letter-exchange"] = q.DeadLetterExchange
		args["x-delivery-limit"] = DeliveryLimit
	}
	return args
}

// Declarer là phần của *amqp.Channel dùng để khai báo.
type Declarer interface {
	ExchangeDeclare(name, kind string, durable, autoDelete, internal, noWait bool, args amqp.Table) error
	QueueDeclare(name string, durable, autoDelete, exclusive, noWait bool, args amqp.Table) (amqp.Queue, error)
	QueueBind(name, key, exchange string, noWait bool, args amqp.Table) error
}

// Declare khai báo exchange, hàng đợi và liên kết. Khai báo lặp lại với cùng tham số là an
// toàn; khác tham số thì broker trả lỗi PRECONDITION_FAILED.
func Declare(ch Declarer, t Topology) error {
	for _, ex := range t.Exchanges {
		if err := ch.ExchangeDeclare(ex.Name, ex.Kind, ex.Durable, false, false, false, nil); err != nil {
			return fmt.Errorf("khai báo exchange %s: %w", ex.Name, err)
		}
	}
	for _, q := range t.Queues {
		if _, err := ch.QueueDeclare(q.Name, true, false, false, false, q.queueArgs()); err != nil {
			return fmt.Errorf("khai báo hàng đợi %s: %w", q.Name, err)
		}
		for _, key := range q.Bindings {
			if err := ch.QueueBind(q.Name, key, q.Exchange, false, nil); err != nil {
				return fmt.Errorf("liên kết %s -> %s (%s): %w", q.Exchange, q.Name, key, err)
			}
		}
	}
	return nil
}
