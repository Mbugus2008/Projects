// Temporary smoke check: parses captured live API payloads with the app's real models.
// Run with: dart run tool/api_smoke_check.dart
import 'dart:io';

import 'package:kanisa/Network/results.dart';
import 'package:kanisa/models/account_model.dart';
import 'package:kanisa/models/payment.dart';
import 'package:kanisa/models/vote_head.dart';

String read(String name) => File('tool/samples/$name').readAsStringSync();

Future<void> main() async {
  // 1. POST /customer -> Results<Customer>
  final memberResult = Results<Customer>.fromJson(read('member.json'),
      (item) => Customer.fromJson(item as Map<String, dynamic>));
  final member = memberResult.Contents;
  print('member     : Code=${memberResult.Code} '
      '${member?.No} ${member?.Name} gender=${member?.Gender} '
      'role=${member?.Relationship} dob=${member?.Date_of_Birth} '
      'groups=${member?.MembersGroups?.map((g) => g.Global_Dimension_2_Code).join("/")}');

  // 2. GET /household-members -> ListResults<Customer>
  final household = ListResults<Customer>.fromJson(
      read('household.json'), (m) => Customer.fromJson(m));
  print('household  : '
      '${household.Contents?.map((m) => '${m.No}:${m.Name}(role=${m.Relationship})').join(", ")}');

  // 3. GET /voteheads -> ListResults<VoteHead>
  final voteHeads = ListResults<VoteHead>.fromJson(
      read('voteheads.json'), (m) => VoteHead.fromJson(m));
  print('voteheads  : ${voteHeads.Contents?.map((v) => v.code).join(", ")}');

  // 4. GET /payments/history -> ListResults<Payment>
  final history = ListResults<Payment>.fromJson(
      read('history.json'), (m) => Payment.fromJson(m));
  print('history    : '
      '${history.Contents?.map((p) => '${p.id}/${p.amount}/${p.status}/${p.mpesaReceiptNumber ?? "-"}').join(", ")}');
}
