#!/usr/bin/perl
# In chuỗi SCRAM-SHA-256 (định dạng pg_authid) của mật khẩu lấy từ biến môi trường có tên là
# đối số thứ nhất. Mật khẩu rõ không đi qua dòng lệnh, không đi qua câu lệnh SQL (db/README.md
# "Mật khẩu và cách chạy migration khi triển khai"). Chỉ dùng mô-đun lõi của Perl.
#
#   perl pg-scram.pl SVC_IDENTITY_PG_PASSWORD
#   → SCRAM-SHA-256$4096:<muối>$<StoredKey>:<ServerKey>
#
# Mật khẩu chỉ nhận ký tự ASCII in được (không cần SASLprep).
use strict;
use warnings;
use Digest::SHA qw(hmac_sha256 sha256);
use MIME::Base64 qw(encode_base64);

my $ITERATIONS = 4096;    # số vòng mặc định của PostgreSQL (scram_iterations)
my $SALT_BYTES = 16;

my $name = shift @ARGV or die "Thiếu tên biến môi trường chứa mật khẩu\n";
my $password = $ENV{$name};
die "Biến $name trống hoặc chưa đặt\n" unless defined $password && length $password;
die "Biến $name chứa ký tự ngoài ASCII in được\n" unless $password =~ /\A[\x20-\x7e]+\z/;

open(my $rnd, '<:raw', '/dev/urandom') or die "Không mở được /dev/urandom: $!\n";
read($rnd, my $salt, $SALT_BYTES) == $SALT_BYTES or die "Không đọc đủ muối\n";
close($rnd);

# PBKDF2-HMAC-SHA256, một khối 32 byte.
my $u = hmac_sha256($salt . pack('N', 1), $password);
my $salted = $u;
for (2 .. $ITERATIONS) {
    $u = hmac_sha256($u, $password);
    $salted ^= $u;
}

my $client_key = hmac_sha256('Client Key', $salted);
my $stored_key = sha256($client_key);
my $server_key = hmac_sha256('Server Key', $salted);

sub b64 { my $s = encode_base64($_[0], ''); return $s; }

printf "SCRAM-SHA-256\$%d:%s\$%s:%s\n", $ITERATIONS, b64($salt), b64($stored_key), b64($server_key);
